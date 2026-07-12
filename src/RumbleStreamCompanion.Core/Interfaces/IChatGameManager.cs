using RumbleStreamCompanion.Core.Models.Chat;
using RumbleStreamCompanion.Core.Models.Events;

namespace RumbleStreamCompanion.Core.Interfaces;

/// <summary>
/// Owns the lifecycle of the chat games (Word Scramble, Trivia, Prediction) and the
/// per-stream leaderboard. It is the only component with concurrency concerns — the games
/// themselves are synchronous state machines.
/// </summary>
public interface IChatGameManager
{
    /// <summary>The current game state (or an Idle snapshot), including the leaderboard.</summary>
    GameStateSnapshot CurrentState { get; }

    /// <summary>
    /// Starts a game of <paramref name="gameType"/>. Any active game is cleanly ended first.
    /// Returns false if games are disabled or the arguments are invalid.
    /// </summary>
    Task<bool> StartGameAsync(GameType gameType, string initiator, string? args, CancellationToken cancellationToken);

    /// <summary>Ends the current game (if any) with the given reason and reveals the answer.</summary>
    Task EndCurrentGameAsync(string reason, CancellationToken cancellationToken);

    /// <summary>Feeds a chat message to the active game (plain-text answers for scramble/trivia).</summary>
    Task HandleChatAsync(ChatMessageReceived message, CancellationToken cancellationToken);

    /// <summary>Records a prediction vote (1-based option) for the active prediction game.</summary>
    Task SubmitPredictionAsync(string username, int optionNumber, CancellationToken cancellationToken);

    /// <summary>Resolves the active prediction to <paramref name="winningOption"/> (1-based), awarding points.</summary>
    Task<bool> ResolvePredictionAsync(int winningOption, CancellationToken cancellationToken);

    /// <summary>Ends any active game and clears the leaderboard for the next session.</summary>
    Task OnStreamEndedAsync(CancellationToken cancellationToken);
}
