using RumbleStreamCompanion.Core.Results;

namespace RumbleStreamCompanion.Core.Interfaces;

/// <summary>
/// Abstracts the HTTP polling of the Rumble livestream data API.
/// </summary>
public interface IRumbleApiClient
{
    /// <summary>
    /// Polls the Rumble API once and returns a discriminated result indicating
    /// success, network failure, parse failure, rate limiting, or an HTTP error.
    /// </summary>
    Task<RumbleApiResult> PollAsync(CancellationToken cancellationToken);
}
