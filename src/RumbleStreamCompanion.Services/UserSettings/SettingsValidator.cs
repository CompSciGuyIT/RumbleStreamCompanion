using Microsoft.Extensions.Logging;

namespace RumbleStreamCompanion.Services.UserSettings;

/// <summary>
/// Validates candidate user settings before they are saved. Performs a live ping
/// to the Rumble API so the UI can confirm the key/stream combination is valid.
/// </summary>
public interface ISettingsValidator
{
    Task<ValidationResult> ValidateRumbleAsync(
        string apiKey,
        string? baseUrl,
        CancellationToken ct = default);
}

public sealed record ValidationResult(bool Ok, string Message, int? HttpStatus = null);

public sealed class SettingsValidator : ISettingsValidator
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<SettingsValidator> _logger;

    public SettingsValidator(
        IHttpClientFactory httpClientFactory,
        ILogger<SettingsValidator> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public async Task<ValidationResult> ValidateRumbleAsync(
        string apiKey,
        string? baseUrl,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return new ValidationResult(false, "API key is required.");
        }

        // The user's API key is the full livestream endpoint including the secret key path.
        // Example format: https://rumble.com/-livestream-api/get-data?key=<secret>
        // We use the configured full URL (apiKey) directly for the ping.
        string pingUrl;
        if (apiKey.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || apiKey.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            pingUrl = apiKey;
        }
        else
        {
            var effectiveBase = string.IsNullOrWhiteSpace(baseUrl)
                ? "https://rumble.com"
                : baseUrl.TrimEnd('/');
            // Escape the key — mirrors RumbleApiClient.BuildRequestUrl so the validated
            // URL and the polled URL stay identical (no validate-vs-poll split-brain).
            pingUrl = $"{effectiveBase}/-livestream-api/get-data?key={Uri.EscapeDataString(apiKey)}";
        }

        try
        {
            using var client = _httpClientFactory.CreateClient("SettingsValidator");
            client.Timeout = TimeSpan.FromSeconds(8);

            using var resp = await client.GetAsync(pingUrl, ct).ConfigureAwait(false);
            var status = (int)resp.StatusCode;

            return status switch
            {
                >= 200 and < 300 => new ValidationResult(true, "Rumble API responded successfully.", status),
                401 or 403 => new ValidationResult(false, "Rumble rejected the key (unauthorized).", status),
                400 => new ValidationResult(false, "Rumble returned HTTP 400 — the key or URL looks malformed.", status),
                404 => new ValidationResult(false, "Rumble returned HTTP 404 — stream not found.", status),
                >= 500 => new ValidationResult(false, $"Rumble returned HTTP {status} — try again later.", status),
                _ => new ValidationResult(false, $"Rumble returned unexpected HTTP {status}.", status),
            };
        }
        catch (TaskCanceledException)
        {
            return new ValidationResult(false, "Timed out contacting Rumble (8s).");
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "Network error validating Rumble key");
            return new ValidationResult(false, $"Network error: {ex.Message}");
        }
    }
}
