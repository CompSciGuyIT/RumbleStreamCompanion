using Microsoft.Extensions.Logging;

namespace RumbleStreamCompanion.Services;

/// <summary>
/// Thread-safe tracker that records the outcome of each Rumble API poll cycle.
/// <para>
/// The <see cref="Polling.RumblePollingService"/> calls <see cref="RecordSuccess"/> or
/// <see cref="RecordFailure"/> after every poll. The <see cref="StreamHealthWatchdog"/>
/// reads the exposed state to decide whether the API is stale or failing.
/// </para>
/// </summary>
public sealed class PollHealthTracker
{
    private readonly object _lock = new();
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<PollHealthTracker> _logger;

    private DateTimeOffset? _lastSuccessTime;
    private int _consecutiveFailures;

    public PollHealthTracker(TimeProvider timeProvider, ILogger<PollHealthTracker> logger)
    {
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>
    /// The timestamp of the most recent successful poll, or <see langword="null"/> if no
    /// successful poll has occurred yet.
    /// </summary>
    public DateTimeOffset? LastSuccessTime
    {
        get { lock (_lock) return _lastSuccessTime; }
    }

    /// <summary>
    /// The number of consecutive poll failures since the last success (or since startup).
    /// </summary>
    public int ConsecutiveFailures
    {
        get { lock (_lock) return _consecutiveFailures; }
    }

    /// <summary>
    /// Records a successful poll. Resets the consecutive failure counter and updates the
    /// last success timestamp to <see cref="TimeProvider.GetUtcNow"/>.
    /// </summary>
    public void RecordSuccess()
    {
        lock (_lock)
        {
            _lastSuccessTime = _timeProvider.GetUtcNow();
            _consecutiveFailures = 0;
        }

        _logger.LogDebug("Poll success recorded at {Time}", _lastSuccessTime);
    }

    /// <summary>
    /// Records a failed poll. Increments the consecutive failure counter.
    /// </summary>
    public void RecordFailure()
    {
        int count;
        lock (_lock)
        {
            _consecutiveFailures++;
            count = _consecutiveFailures;
        }

        _logger.LogDebug("Poll failure recorded. Consecutive failures: {Count}", count);
    }

    /// <summary>
    /// Resets the tracker to its initial state. Called when a new session begins.
    /// </summary>
    public void Reset()
    {
        lock (_lock)
        {
            _lastSuccessTime = null;
            _consecutiveFailures = 0;
        }
    }
}
