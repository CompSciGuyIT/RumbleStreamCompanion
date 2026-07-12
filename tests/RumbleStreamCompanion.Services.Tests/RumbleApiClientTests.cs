using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Core.Results;
using RumbleStreamCompanion.Services;

namespace RumbleStreamCompanion.Services.Tests;

/// <summary>
/// Tests for <see cref="RumbleApiClient"/> covering success, error, rate-limit, and redaction scenarios.
/// Uses a stub <see cref="HttpMessageHandler"/> so no real HTTP calls are made.
/// </summary>
public class RumbleApiClientTests
{
    private const string SampleLiveJson = """
        {
            "now": "2026-04-19T00:00:00+00:00",
            "type": "video",
            "user_id": "u123",
            "channel_id": "c456",
            "followers": {
                "num_followers": 2,
                "num_followers_total": 100,
                "latest_follower": { "username": "alice", "followed_on": "2026-04-19T00:00:00+00:00" },
                "recent_followers": []
            },
            "subscribers": {
                "num_subscribers": 5,
                "latest_subscriber": null,
                "recent_subscribers": []
            },
            "gifted_subs": {
                "num_gifted_subs": 1,
                "latest_gifted_sub": null,
                "recent_gifted_subs": []
            },
            "livestreams": [
                {
                    "id": "ls-001",
                    "title": "Test Stream",
                    "is_live": true,
                    "watching_now": 42,
                    "likes": 10,
                    "dislikes": 1,
                    "created_on": "2026-04-19T00:00:00+00:00",
                    "stream_key": "rtmp-secret-key-abc123",
                    "categories": { "primary": { "slug": "gaming", "title": "Gaming" } },
                    "chat": {
                        "latest_message": null,
                        "recent_messages": [],
                        "latest_rant": null,
                        "recent_rants": []
                    }
                }
            ]
        }
        """;

    private static RumbleApiClient CreateClient(
        HttpMessageHandler handler,
        string apiKey = "test-api-key",
        int timeoutSeconds = 5)
    {
        var options = Options.Create(new RumbleApiOptions
        {
            ApiKey = apiKey,
            BaseUrl = "https://rumble.com/-livestream-api/get-data",
            TimeoutSeconds = timeoutSeconds
        });

        var httpClient = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(timeoutSeconds)
        };

        return new RumbleApiClient(httpClient, options, NullLogger<RumbleApiClient>.Instance);
    }

    // ── Success Scenarios ───────────────────────────────────────────

    [Fact]
    public async Task PollAsync_SuccessfulResponse_ReturnsSuccess()
    {
        var handler = new StubHandler(HttpStatusCode.OK, SampleLiveJson);
        var client = CreateClient(handler);

        var result = await client.PollAsync(CancellationToken.None);

        var success = Assert.IsType<RumbleApiResult.Success>(result);
        Assert.NotNull(success.Data);
        Assert.Equal("u123", success.Data.UserId);
        Assert.Equal("c456", success.Data.ChannelId);
        Assert.True(success.LatencyMs >= 0);
    }

    [Fact]
    public async Task PollAsync_SuccessfulResponse_DeserializesFollowerCount()
    {
        var handler = new StubHandler(HttpStatusCode.OK, SampleLiveJson);
        var client = CreateClient(handler);

        var result = await client.PollAsync(CancellationToken.None);

        var success = Assert.IsType<RumbleApiResult.Success>(result);
        Assert.NotNull(success.Data.Followers);
        Assert.Equal(2, success.Data.Followers.NumFollowers);
        Assert.Equal(100, success.Data.Followers.NumFollowersTotal);
    }

    [Fact]
    public async Task PollAsync_SuccessfulResponse_DeserializesLivestream()
    {
        var handler = new StubHandler(HttpStatusCode.OK, SampleLiveJson);
        var client = CreateClient(handler);

        var result = await client.PollAsync(CancellationToken.None);

        var success = Assert.IsType<RumbleApiResult.Success>(result);
        Assert.Single(success.Data.Livestreams);
        var ls = success.Data.Livestreams[0];
        Assert.Equal("ls-001", ls.Id);
        Assert.Equal("Test Stream", ls.Title);
        Assert.True(ls.IsLive);
        Assert.Equal(42, ls.WatchingNow);
    }

    // ── Stream Key Redaction ────────────────────────────────────────

    [Fact]
    public async Task PollAsync_RedactsStreamKeyFromLivestreams()
    {
        var handler = new StubHandler(HttpStatusCode.OK, SampleLiveJson);
        var client = CreateClient(handler);

        var result = await client.PollAsync(CancellationToken.None);

        var success = Assert.IsType<RumbleApiResult.Success>(result);
        Assert.Single(success.Data.Livestreams);
        Assert.Null(success.Data.Livestreams[0].StreamKey);
    }

    [Fact]
    public async Task PollAsync_StreamKeyNullInSource_StillReturnsSuccess()
    {
        // JSON with no stream_key field at all.
        var json = """
            {
                "now": "2026-04-19T00:00:00+00:00",
                "livestreams": [
                    {
                        "id": "ls-002",
                        "title": "No Key Stream",
                        "is_live": true,
                        "watching_now": 5,
                        "likes": 0,
                        "dislikes": 0
                    }
                ]
            }
            """;
        var handler = new StubHandler(HttpStatusCode.OK, json);
        var client = CreateClient(handler);

        var result = await client.PollAsync(CancellationToken.None);

        var success = Assert.IsType<RumbleApiResult.Success>(result);
        Assert.Null(success.Data.Livestreams[0].StreamKey);
    }

    // ── API Key in URL ──────────────────────────────────────────────

    [Fact]
    public async Task PollAsync_IncludesApiKeyInRequestUrl()
    {
        var handler = new StubHandler(HttpStatusCode.OK, SampleLiveJson);
        var client = CreateClient(handler, apiKey: "my-secret-key");

        await client.PollAsync(CancellationToken.None);

        Assert.NotNull(handler.LastRequestUri);
        Assert.Contains("key=my-secret-key", handler.LastRequestUri.ToString());
    }

    [Fact]
    public async Task PollAsync_UsesFullUrlVerbatim_WhenApiKeyIsAUrl()
    {
        // When the user pastes the full Rumble livestream URL into the ApiKey field
        // (the same form SettingsValidator accepts), the polling client must use it
        // verbatim instead of appending it to BaseUrl, otherwise the resulting URL
        // is doubly-nested and Rumble returns 403.
        var handler = new StubHandler(HttpStatusCode.OK, SampleLiveJson);
        var fullUrl = "https://rumble.com/-livestream-api/get-data?key=secret-token";
        var client = CreateClient(handler, apiKey: fullUrl);

        await client.PollAsync(CancellationToken.None);

        Assert.NotNull(handler.LastRequestUri);
        Assert.Equal(fullUrl, handler.LastRequestUri!.ToString());
    }

    // ── Rate Limiting (429) ─────────────────────────────────────────

    [Fact]
    public async Task PollAsync_Http429_ReturnsRateLimited()
    {
        var handler = new StubHandler(HttpStatusCode.TooManyRequests, "");
        var client = CreateClient(handler);

        var result = await client.PollAsync(CancellationToken.None);

        Assert.IsType<RumbleApiResult.RateLimited>(result);
    }

    [Fact]
    public async Task PollAsync_Http429WithRetryAfterHeader_ParsesRetrySeconds()
    {
        var handler = new StubHandler(HttpStatusCode.TooManyRequests, "", retryAfterSeconds: 30);
        var client = CreateClient(handler);

        var result = await client.PollAsync(CancellationToken.None);

        var rateLimited = Assert.IsType<RumbleApiResult.RateLimited>(result);
        Assert.Equal(30, rateLimited.RetryAfterSeconds);
    }

    // ── HTTP Errors (non-429) ───────────────────────────────────────

    [Fact]
    public async Task PollAsync_Http500_ReturnsHttpError()
    {
        var handler = new StubHandler(HttpStatusCode.InternalServerError, "");
        var client = CreateClient(handler);

        var result = await client.PollAsync(CancellationToken.None);

        var httpError = Assert.IsType<RumbleApiResult.HttpError>(result);
        Assert.Equal(500, httpError.StatusCode);
    }

    [Fact]
    public async Task PollAsync_Http403_ReturnsHttpError()
    {
        var handler = new StubHandler(HttpStatusCode.Forbidden, "");
        var client = CreateClient(handler);

        var result = await client.PollAsync(CancellationToken.None);

        var httpError = Assert.IsType<RumbleApiResult.HttpError>(result);
        Assert.Equal(403, httpError.StatusCode);
    }

    // ── Network Errors ──────────────────────────────────────────────

    [Fact]
    public async Task PollAsync_NetworkFailure_ReturnsNetworkError()
    {
        var handler = new ThrowingHandler(new HttpRequestException("DNS resolution failed"));
        var client = CreateClient(handler);

        var result = await client.PollAsync(CancellationToken.None);

        var networkError = Assert.IsType<RumbleApiResult.NetworkError>(result);
        Assert.Contains("DNS resolution failed", networkError.Message);
    }

    [Fact]
    public async Task PollAsync_Timeout_ReturnsNetworkError()
    {
        // Simulate HttpClient timeout by throwing TaskCanceledException with a non-cancelled token.
        var handler = new ThrowingHandler(
            new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout"));
        var client = CreateClient(handler);

        var result = await client.PollAsync(CancellationToken.None);

        var networkError = Assert.IsType<RumbleApiResult.NetworkError>(result);
        Assert.Contains("timed out", networkError.Message);
    }

    // ── Parse Errors ────────────────────────────────────────────────

    [Fact]
    public async Task PollAsync_InvalidJson_ReturnsParseError()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "this is not json");
        var client = CreateClient(handler);

        var result = await client.PollAsync(CancellationToken.None);

        var parseError = Assert.IsType<RumbleApiResult.ParseError>(result);
        Assert.NotNull(parseError.RawJson);
        Assert.Contains("this is not json", parseError.RawJson);
    }

    [Fact]
    public async Task PollAsync_NullBody_ReturnsParseError()
    {
        // "null" is valid JSON but deserializes to null.
        var handler = new StubHandler(HttpStatusCode.OK, "null");
        var client = CreateClient(handler);

        var result = await client.PollAsync(CancellationToken.None);

        var parseError = Assert.IsType<RumbleApiResult.ParseError>(result);
        Assert.Contains("null", parseError.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PollAsync_VeryLargeInvalidJson_TruncatesRawJsonInParseError()
    {
        // Generate a long invalid JSON string (over 2000 chars).
        var longJson = new string('x', 5000);
        var handler = new StubHandler(HttpStatusCode.OK, longJson);
        var client = CreateClient(handler);

        var result = await client.PollAsync(CancellationToken.None);

        var parseError = Assert.IsType<RumbleApiResult.ParseError>(result);
        Assert.NotNull(parseError.RawJson);
        Assert.True(parseError.RawJson.Length <= 2020); // 2000 + "[truncated]" suffix
        Assert.EndsWith("...[truncated]", parseError.RawJson);
    }

    // ── Offline Response (empty livestreams) ────────────────────────

    [Fact]
    public async Task PollAsync_OfflineResponse_ReturnsEmptyLivestreams()
    {
        var offlineJson = """
            {
                "now": "2026-04-19T00:00:00+00:00",
                "type": "video",
                "user_id": "u123",
                "channel_id": "c456",
                "followers": { "num_followers": 0, "num_followers_total": 50, "recent_followers": [] },
                "subscribers": { "num_subscribers": 0, "recent_subscribers": [] },
                "gifted_subs": { "num_gifted_subs": 0, "recent_gifted_subs": [] },
                "livestreams": []
            }
            """;
        var handler = new StubHandler(HttpStatusCode.OK, offlineJson);
        var client = CreateClient(handler);

        var result = await client.PollAsync(CancellationToken.None);

        var success = Assert.IsType<RumbleApiResult.Success>(result);
        Assert.Empty(success.Data.Livestreams);
    }

    // ── Extension Data Passthrough ──────────────────────────────────

    [Fact]
    public async Task PollAsync_UnknownFields_CapturedInExtensionData()
    {
        var json = """
            {
                "now": "2026-04-19T00:00:00+00:00",
                "some_new_field": "surprise",
                "livestreams": []
            }
            """;
        var handler = new StubHandler(HttpStatusCode.OK, json);
        var client = CreateClient(handler);

        var result = await client.PollAsync(CancellationToken.None);

        var success = Assert.IsType<RumbleApiResult.Success>(result);
        Assert.NotNull(success.Data.ExtensionData);
        Assert.True(success.Data.ExtensionData.ContainsKey("some_new_field"));
    }

    // ── Test Doubles ────────────────────────────────────────────────

    /// <summary>
    /// A stub <see cref="HttpMessageHandler"/> that returns a fixed status code and body.
    /// </summary>
    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _statusCode;
        private readonly string _body;
        private readonly int? _retryAfterSeconds;

        public Uri? LastRequestUri { get; private set; }

        public StubHandler(HttpStatusCode statusCode, string body, int? retryAfterSeconds = null)
        {
            _statusCode = statusCode;
            _body = body;
            _retryAfterSeconds = retryAfterSeconds;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            LastRequestUri = request.RequestUri;
            var response = new HttpResponseMessage(_statusCode)
            {
                Content = new StringContent(_body, Encoding.UTF8, "application/json")
            };

            if (_retryAfterSeconds.HasValue)
            {
                response.Headers.RetryAfter = new RetryConditionHeaderValue(
                    TimeSpan.FromSeconds(_retryAfterSeconds.Value));
            }

            return Task.FromResult(response);
        }
    }

    /// <summary>
    /// A stub <see cref="HttpMessageHandler"/> that always throws the provided exception.
    /// </summary>
    private sealed class ThrowingHandler : HttpMessageHandler
    {
        private readonly Exception _exception;

        public ThrowingHandler(Exception exception) => _exception = exception;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            throw _exception;
        }
    }
}
