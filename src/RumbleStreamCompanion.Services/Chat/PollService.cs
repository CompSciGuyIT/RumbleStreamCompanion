using System.Threading;
using Microsoft.Extensions.Logging;
using RumbleStreamCompanion.Core.Interfaces;
using RumbleStreamCompanion.Core.Models.Chat;

namespace RumbleStreamCompanion.Services.Chat;

/// <summary>
/// A lightweight streamer-driven Q&amp;A poll, separate from the games by design: a poll has
/// no winners or points and can run alongside a scramble/trivia round. State is guarded by a
/// single <see cref="Lock"/>; broadcasts happen after the lock is released (never await under
/// the lock).
/// </summary>
public sealed class PollService
{
    private readonly IOverlayHost _overlayHost;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<PollService> _logger;
    private readonly Lock _lock = new();

    private PollState? _active;

    public PollService(
        IOverlayHost overlayHost,
        TimeProvider timeProvider,
        ILogger<PollService> logger)
    {
        _overlayHost = overlayHost;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>
    /// Starts a poll. Returns false when the question is blank, there are fewer than 2 or
    /// more than 6 options, or a poll is already active. Broadcasts the zeroed snapshot.
    /// </summary>
    public async Task<bool> StartAsync(string question, IReadOnlyList<string> options, CancellationToken ct)
    {
        PollSnapshot snapshot;
        lock (_lock)
        {
            if (_active is not null)
                return false;
            if (string.IsNullOrWhiteSpace(question))
                return false;
            if (options is null || options.Count < 2 || options.Count > 6)
                return false;

            _active = new PollState
            {
                Question = question.Trim(),
                Options = [.. options.Select(o => o.Trim())],
                StartedAt = _timeProvider.GetUtcNow()
            };
            snapshot = BuildSnapshot(_active, isActive: true);
        }

        _logger.LogInformation("Poll started: {Question} ({Count} options)", question, options.Count);
        await _overlayHost.BroadcastPollStateAsync(snapshot, ct);
        return true;
    }

    /// <summary>
    /// Records a vote (1-based option). Returns false for an inactive poll or an
    /// out-of-range option. A re-vote replaces the user's previous choice. Broadcasts.
    /// </summary>
    public async Task<bool> VoteAsync(string username, int optionNumber, CancellationToken ct)
    {
        PollSnapshot snapshot;
        lock (_lock)
        {
            if (_active is null)
                return false;
            if (optionNumber < 1 || optionNumber > _active.Options.Count)
                return false;
            if (string.IsNullOrWhiteSpace(username))
                return false;

            _active.VotesByUser[username] = optionNumber - 1; // store 0-based; re-vote replaces
            snapshot = BuildSnapshot(_active, isActive: true);
        }

        await _overlayHost.BroadcastPollStateAsync(snapshot, ct);
        return true;
    }

    /// <summary>
    /// Ends the active poll, returning its <see cref="PollResult"/> (or null if none active).
    /// Broadcasts a final snapshot with <c>IsActive = false</c>.
    /// </summary>
    public async Task<PollResult?> EndAsync(CancellationToken ct)
    {
        PollSnapshot snapshot;
        PollResult result;
        lock (_lock)
        {
            if (_active is null)
                return null;

            var tallies = Tally(_active);
            var winningIndex = ArgMax(tallies); // ties -> lowest index
            result = new PollResult
            {
                Question = _active.Question,
                Options = _active.Options,
                Tallies = tallies,
                TotalVotes = _active.VotesByUser.Count,
                WinningOption = winningIndex + 1 // 1-based
            };
            snapshot = BuildSnapshot(_active, isActive: false);
            _active = null;
        }

        _logger.LogInformation("Poll ended: winning option {Option}", result.WinningOption);
        await _overlayHost.BroadcastPollStateAsync(snapshot, ct);
        return result;
    }

    /// <summary>Returns the current poll snapshot, or null when no poll is active.</summary>
    public PollSnapshot? GetSnapshot()
    {
        lock (_lock)
        {
            return _active is null ? null : BuildSnapshot(_active, isActive: true);
        }
    }

    // ── Helpers (called under the lock) ──────────────────────────────

    private static PollSnapshot BuildSnapshot(PollState state, bool isActive) => new()
    {
        Question = state.Question,
        Options = state.Options,
        Tallies = Tally(state),
        TotalVotes = state.VotesByUser.Count,
        IsActive = isActive,
        StartedAt = state.StartedAt
    };

    private static int[] Tally(PollState state)
    {
        var tallies = new int[state.Options.Count];
        foreach (var optionIndex in state.VotesByUser.Values)
        {
            if (optionIndex >= 0 && optionIndex < tallies.Length)
                tallies[optionIndex]++;
        }
        return tallies;
    }

    private static int ArgMax(int[] values)
    {
        var best = 0;
        for (var i = 1; i < values.Length; i++)
        {
            if (values[i] > values[best]) // strict > keeps the lowest index on ties
                best = i;
        }
        return values.Length == 0 ? 0 : best;
    }

    private sealed class PollState
    {
        public required string Question { get; init; }
        public required IReadOnlyList<string> Options { get; init; }
        public Dictionary<string, int> VotesByUser { get; } = new(StringComparer.OrdinalIgnoreCase);
        public required DateTimeOffset StartedAt { get; init; }
    }
}
