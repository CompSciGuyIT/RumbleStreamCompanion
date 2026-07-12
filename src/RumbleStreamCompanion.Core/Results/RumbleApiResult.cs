using RumbleStreamCompanion.Core.Models.RumbleApi;

namespace RumbleStreamCompanion.Core.Results;

/// <summary>
/// Discriminated union representing all possible outcomes of a single Rumble API poll.
/// Use pattern matching to handle each case:
/// <code>
/// var result = await client.PollAsync(ct);
/// if (result is RumbleApiResult.Success s) { /* use s.Data */ }
/// </code>
/// </summary>
public abstract record RumbleApiResult
{
    // Prevent external inheritance — all cases are defined here.
    private RumbleApiResult() { }

    /// <summary>
    /// The poll succeeded and a deserialized response is available.
    /// </summary>
    public sealed record Success(
        RumbleLivestreamResponse Data,
        int LatencyMs,
        DateTimeOffset Timestamp) : RumbleApiResult;

    /// <summary>
    /// The poll failed due to a network-level error (e.g. DNS failure, connection refused,
    /// request timeout).
    /// </summary>
    public sealed record NetworkError(
        string Message,
        DateTimeOffset Timestamp) : RumbleApiResult;

    /// <summary>
    /// The HTTP response was received but the body could not be deserialized into a
    /// <see cref="RumbleLivestreamResponse"/>.
    /// </summary>
    public sealed record ParseError(
        string Message,
        string? RawJson,
        DateTimeOffset Timestamp) : RumbleApiResult;

    /// <summary>
    /// The server responded with HTTP 429 or an equivalent rate-limit indication.
    /// </summary>
    public sealed record RateLimited(
        int? RetryAfterSeconds,
        DateTimeOffset Timestamp) : RumbleApiResult;

    /// <summary>
    /// The server responded with a non-success, non-429 HTTP status code.
    /// </summary>
    public sealed record HttpError(
        int StatusCode,
        string Message,
        DateTimeOffset Timestamp) : RumbleApiResult;
}
