using System.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Core.Interfaces;
using RumbleStreamCompanion.Core.Models.Chat;
using RumbleStreamCompanion.Core.Models.Events;

namespace RumbleStreamCompanion.Services.Chat.Games;

/// <summary>
/// Owns the active chat game and the per-stream leaderboard. It is the only component with
/// concurrency concerns — the games are synchronous state machines. State is guarded by a
/// single <see cref="Lock"/>; snapshots/payloads are captured inside the lock and broadcast
/// only after it is released (never await under the lock).
/// </summary>
public sealed class ChatGameManager : IChatGameManager, IDisposable
{
    private readonly ITriviaQuestionProvider _triviaProvider;
    private readonly IScrambleWordProvider _wordProvider;
    private readonly IOverlayHost _overlayHost;
    private readonly IOptionsMonitor<ChatGameOptions> _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ChatGameManager> _logger;

    private readonly Lock _lock = new();
    private readonly Dictionary<string, int> _leaderboard = new(StringComparer.OrdinalIgnoreCase);

    private IChatGame? _active;
    private DateTimeOffset? _activeStartedAt;
    private DateTimeOffset? _activeEndsAt;
    private CancellationTokenSource? _roundTimeoutCts;

    public ChatGameManager(
        ITriviaQuestionProvider triviaProvider,
        IScrambleWordProvider wordProvider,
        IOverlayHost overlayHost,
        IOptionsMonitor<ChatGameOptions> options,
        TimeProvider timeProvider,
        ILogger<ChatGameManager> logger)
    {
        _triviaProvider = triviaProvider;
        _wordProvider = wordProvider;
        _overlayHost = overlayHost;
        _options = options;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public GameStateSnapshot CurrentState
    {
        get
        {
            lock (_lock)
            {
                return _active is null
                    ? BuildIdleSnapshotLocked()
                    : BuildSnapshotLocked(GamePhase.Running, null, null);
            }
        }
    }

    public async Task<bool> StartGameAsync(GameType gameType, string initiator, string? args, CancellationToken cancellationToken)
    {
        var opts = _options.CurrentValue;
        if (!opts.Enabled)
            return false;

        // Clean transition: end any active game first (broadcasts its end) before the new one.
        await EndCurrentGameAsync("replaced by new game", cancellationToken);

        IChatGame game;
        switch (gameType)
        {
            case GameType.WordScramble:
                game = new WordScrambleGame(_wordProvider);
                break;
            case GameType.Trivia:
                game = new TriviaGame(_triviaProvider);
                break;
            case GameType.Prediction:
                var prediction = PredictionGame.Create(args);
                if (prediction is null)
                    return false; // parse failure — broadcast nothing
                game = prediction;
                break;
            default:
                return false;
        }

        var timed = gameType is GameType.WordScramble or GameType.Trivia;
        var startedAt = _timeProvider.GetUtcNow();
        var endsAt = timed ? startedAt.AddSeconds(opts.RoundSeconds) : (DateTimeOffset?)null;

        GameStateSnapshot snapshot;
        CancellationTokenSource? timeoutCts = null;
        lock (_lock)
        {
            _active = game;
            _activeStartedAt = startedAt;
            _activeEndsAt = endsAt;
            if (timed)
            {
                _roundTimeoutCts = new CancellationTokenSource();
                timeoutCts = _roundTimeoutCts;
            }
            snapshot = BuildSnapshotLocked(GamePhase.Running, null, null);
        }

        _logger.LogInformation("Game started: {Type} by {Initiator}", gameType, initiator);
        await _overlayHost.BroadcastGameStateAsync(snapshot, cancellationToken);

        if (timed && timeoutCts is not null)
            _ = RunRoundTimeoutAsync(timeoutCts, opts.RoundSeconds);

        return true;
    }

    public async Task HandleChatAsync(ChatMessageReceived message, CancellationToken cancellationToken)
    {
        if (!_options.CurrentValue.Enabled)
            return;

        GameStateSnapshot? snapshot = null;
        lock (_lock)
        {
            if (_active is null)
                return;

            var result = _active.HandleChat(message);
            if (!result.IsWinner || result.Winner is null)
                return;

            var points = _options.CurrentValue.PointsPerWin;
            AwardPointsLocked(result.Winner, points);
            CancelRoundTimeoutLocked();

            var msg = $"{result.Winner} wins! {_active.AnswerReveal} (+{points} pts)";
            snapshot = BuildSnapshotLocked(GamePhase.Ended, msg, [result.Winner]);
            ClearActiveLocked();
        }

        await _overlayHost.BroadcastGameStateAsync(snapshot!, cancellationToken);
    }

    public async Task SubmitPredictionAsync(string username, int optionNumber, CancellationToken cancellationToken)
    {
        GameStateSnapshot? snapshot = null;
        lock (_lock)
        {
            if (_active is not PredictionGame prediction)
                return;

            prediction.RecordVote(username, optionNumber);
            snapshot = BuildSnapshotLocked(GamePhase.Running, null, null);
        }

        await _overlayHost.BroadcastGameStateAsync(snapshot!, cancellationToken);
    }

    public async Task<bool> ResolvePredictionAsync(int winningOption, CancellationToken cancellationToken)
    {
        GameStateSnapshot? snapshot = null;
        lock (_lock)
        {
            if (_active is not PredictionGame prediction)
                return false;

            var winners = prediction.Resolve(winningOption);
            var points = _options.CurrentValue.PointsPerWin;
            foreach (var winner in winners)
                AwardPointsLocked(winner, points);

            var shown = winners.Take(10).ToArray();
            var extra = winners.Count - shown.Length;
            var msg = winners.Count == 0
                ? $"Prediction resolved: option {winningOption}. No winners."
                : $"Prediction resolved: option {winningOption}! Winners: {string.Join(", ", shown)}"
                  + (extra > 0 ? $" +{extra} more" : string.Empty)
                  + $" (+{points} pts)";

            snapshot = BuildSnapshotLocked(GamePhase.Ended, msg, shown);
            ClearActiveLocked();
        }

        await _overlayHost.BroadcastGameStateAsync(snapshot!, cancellationToken);
        return true;
    }

    public async Task EndCurrentGameAsync(string reason, CancellationToken cancellationToken)
    {
        GameStateSnapshot? snapshot = null;
        lock (_lock)
        {
            if (_active is null)
                return;

            CancelRoundTimeoutLocked();

            var msg = _active is PredictionGame
                ? $"Prediction cancelled ({reason})."
                : $"{reason} — {_active.AnswerReveal}";

            snapshot = BuildSnapshotLocked(GamePhase.Ended, msg, null);
            ClearActiveLocked();
        }

        await _overlayHost.BroadcastGameStateAsync(snapshot!, cancellationToken);
    }

    public async Task OnStreamEndedAsync(CancellationToken cancellationToken)
    {
        await EndCurrentGameAsync("stream ended", cancellationToken);

        GameStateSnapshot idle;
        lock (_lock)
        {
            _leaderboard.Clear();
            idle = BuildIdleSnapshotLocked();
        }

        await _overlayHost.BroadcastGameStateAsync(idle, cancellationToken);
    }

    /// <summary>
    /// Test seam: simulate the round timer firing (the same path the production timer takes).
    /// </summary>
    internal Task ForceRoundTimeoutAsync(CancellationToken cancellationToken = default)
        => EndCurrentGameAsync("time's up", cancellationToken);

    public void Dispose()
    {
        lock (_lock)
        {
            CancelRoundTimeoutLocked();
        }
    }

    // ── Internals (Locked helpers run while _lock is held) ───────────

    private async Task RunRoundTimeoutAsync(CancellationTokenSource cts, int roundSeconds)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(roundSeconds), _timeProvider, cts.Token);
            await EndCurrentGameAsync("time's up", CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            // Cancelled because the game ended early — nothing to do.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Round timeout task failed");
        }
    }

    private void AwardPointsLocked(string username, int points)
    {
        _leaderboard.TryGetValue(username, out var current);
        _leaderboard[username] = current + points;
    }

    private void CancelRoundTimeoutLocked()
    {
        if (_roundTimeoutCts is not null)
        {
            _roundTimeoutCts.Cancel();
            _roundTimeoutCts.Dispose();
            _roundTimeoutCts = null;
        }
    }

    private void ClearActiveLocked()
    {
        _active = null;
        _activeStartedAt = null;
        _activeEndsAt = null;
    }

    private GameStateSnapshot BuildSnapshotLocked(GamePhase phase, string? message, IReadOnlyList<string>? winners)
    {
        var game = _active!;
        return new GameStateSnapshot
        {
            GameType = game.Type,
            Phase = phase,
            Prompt = game.Prompt,
            Options = game.Options,
            Tallies = game.Tallies,
            Winners = winners ?? [],
            Message = message,
            StartedAt = _activeStartedAt,
            EndsAt = _activeEndsAt,
            Leaderboard = LeaderboardLocked()
        };
    }

    private GameStateSnapshot BuildIdleSnapshotLocked() => new()
    {
        GameType = GameType.None,
        Phase = GamePhase.Idle,
        Leaderboard = LeaderboardLocked()
    };

    private IReadOnlyList<LeaderboardEntry> LeaderboardLocked()
    {
        var max = _options.CurrentValue.MaxLeaderboardEntries;
        return _leaderboard
            .OrderByDescending(kv => kv.Value)
            .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Take(max)
            .Select(kv => new LeaderboardEntry { Username = kv.Key, Points = kv.Value })
            .ToArray();
    }
}
