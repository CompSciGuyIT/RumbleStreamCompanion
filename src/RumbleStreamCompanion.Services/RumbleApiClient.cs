using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Core.Interfaces;
using RumbleStreamCompanion.Core.Models.RumbleApi;
using RumbleStreamCompanion.Core.Results;
using RumbleStreamCompanion.Core.Converters;

namespace RumbleStreamCompanion.Services;

/// <summary>
/// Polls the Rumble livestream data API, deserializes the response, redacts secrets,
/// and returns a <see cref="RumbleApiResult"/> discriminated union.
/// </summary>
public sealed class RumbleApiClient : IRumbleApiClient
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<RumbleApiClient> _logger;
    private readonly RumbleApiOptions _options;

    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    internal static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = false
        };
        options.Converters.Add(new UnixTimestampDateTimeOffsetConverter());
        return options;
    }

    public RumbleApiClient(
        HttpClient httpClient,
        IOptions<RumbleApiOptions> options,
        ILogger<RumbleApiClient> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
        _options = options.Value;
    }

    /// <inheritdoc />
    public async Task<RumbleApiResult> PollAsync(CancellationToken cancellationToken)
    {
        var timestamp = DateTimeOffset.UtcNow;
        var stopwatch = Stopwatch.StartNew();

        HttpResponseMessage response;
        try
        {
            var requestUrl = BuildRequestUrl();
            response = await _httpClient.GetAsync(requestUrl, cancellationToken);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // HttpClient timeout (not caller cancellation).
            _logger.LogWarning("Rumble API request timed out after {Timeout}s", _options.TimeoutSeconds);
            return new RumbleApiResult.NetworkError(
                $"Request timed out after {_options.TimeoutSeconds}s",
                timestamp);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "Rumble API network error");
            return new RumbleApiResult.NetworkError(
                ex.Message,
                timestamp);
        }

        // Handle rate limiting (HTTP 429).
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            int? retryAfter = ParseRetryAfterHeader(response);
            _logger.LogWarning("Rumble API returned 429. Retry-After: {RetryAfter}s", retryAfter);
            return new RumbleApiResult.RateLimited(retryAfter, timestamp);
        }

        // Handle non-success, non-429 status codes.
        if (!response.IsSuccessStatusCode)
        {
            var statusCode = (int)response.StatusCode;
            var reason = response.ReasonPhrase ?? "Unknown";

            // Distinguish a Cloudflare edge block from a Rumble API rejection: the
            // body and cf-ray header identify the blocker (the key is never logged).
            string bodySnippet = "";
            try
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                bodySnippet = TruncateForDiagnostics(body);
            }
            catch { /* diagnostics only — never fail the poll result over the body read */ }
            var cfRay = response.Headers.TryGetValues("cf-ray", out var rays)
                ? string.Join(",", rays) : "(none)";
            var server = response.Headers.TryGetValues("server", out var servers)
                ? string.Join(",", servers) : "(none)";

            _logger.LogWarning(
                "Rumble API returned HTTP {StatusCode}: {Reason}. server={Server} cf-ray={CfRay} body: {Body}",
                statusCode, reason, server, cfRay, bodySnippet);
            return new RumbleApiResult.HttpError(statusCode, reason, timestamp);
        }

        // Read and deserialize the response body.
        string rawJson;
        try
        {
            rawJson = await response.Content.ReadAsStringAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to read Rumble API response body");
            return new RumbleApiResult.NetworkError(
                $"Failed to read response body: {ex.Message}",
                timestamp);
        }

        RumbleLivestreamResponse? data;
        try
        {
            data = JsonSerializer.Deserialize<RumbleLivestreamResponse>(rawJson, JsonOptions);
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Failed to deserialize Rumble API response");
            return new RumbleApiResult.ParseError(
                ex.Message,
                TruncateForDiagnostics(rawJson),
                timestamp);
        }

        if (data is null)
        {
            _logger.LogWarning("Rumble API response deserialized to null");
            return new RumbleApiResult.ParseError(
                "Deserialized response was null",
                TruncateForDiagnostics(rawJson),
                timestamp);
        }

        // Redact the stream_key from every livestream before passing downstream.
        RedactStreamKeys(data);

        stopwatch.Stop();
        var latencyMs = (int)stopwatch.ElapsedMilliseconds;

        _logger.LogDebug("Rumble API poll succeeded in {LatencyMs}ms", latencyMs);
        return new RumbleApiResult.Success(data, latencyMs, timestamp);
    }

    /// <summary>
    /// Constructs the full Rumble API request URL. The API key is appended as a query parameter.
    /// The key itself is never logged.
    ///
    /// Accepts either form for <see cref="RumbleApiOptions.ApiKey"/>:
    ///   - a bare key (appended to <see cref="RumbleApiOptions.BaseUrl"/> as <c>?key=...</c>), or
    ///   - a full Rumble livestream URL (used verbatim).
    /// This mirrors the behaviour of <c>SettingsValidator</c> so the URL the validator
    /// pings is the same URL the polling client requests — no split-brain between
    /// "validate succeeded" and "polling 403s".
    /// </summary>
    private string BuildRequestUrl()
    {
        var key = _options.ApiKey;
        if (!string.IsNullOrEmpty(key)
            && (key.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || key.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
        {
            return key;
        }
        // Escape the key: bare keys containing '+' (or other reserved chars) would
        // otherwise be decoded server-side (+ → space) and rejected with a 403.
        return $"{_options.BaseUrl.TrimEnd('/')}?key={Uri.EscapeDataString(key)}";
    }

    /// <summary>
    /// Strips the <see cref="Livestream.StreamKey"/> field from all livestreams in the response
    /// so that the RTMP ingest secret never reaches downstream services, overlays, logs, or reports.
    /// </summary>
    private static void RedactStreamKeys(RumbleLivestreamResponse response)
    {
        if (response.Livestreams is not { Count: > 0 })
            return;

        for (var i = 0; i < response.Livestreams.Count; i++)
        {
            var ls = response.Livestreams[i];
            if (ls.StreamKey is not null)
            {
                response.Livestreams[i] = ls with { StreamKey = null };
            }
        }
    }

    /// <summary>
    /// Parses the Retry-After header from an HTTP 429 response as whole seconds.
    /// Returns <see langword="null"/> if the header is absent or unparseable.
    /// </summary>
    private static int? ParseRetryAfterHeader(HttpResponseMessage response)
    {
        if (response.Headers.RetryAfter?.Delta is { } delta)
        {
            return (int)delta.TotalSeconds;
        }

        if (response.Headers.RetryAfter?.Date is { } date)
        {
            var seconds = (int)(date - DateTimeOffset.UtcNow).TotalSeconds;
            return seconds > 0 ? seconds : 0;
        }

        return null;
    }

    /// <summary>
    /// Truncates raw JSON for inclusion in a <see cref="RumbleApiResult.ParseError"/> so that
    /// diagnostics stay bounded. Cap: 2000 characters.
    /// </summary>
    private static string TruncateForDiagnostics(string rawJson)
    {
        const int maxLength = 2000;
        return rawJson.Length <= maxLength
            ? rawJson
            : string.Concat(rawJson.AsSpan(0, maxLength), "...[truncated]");
    }
}
