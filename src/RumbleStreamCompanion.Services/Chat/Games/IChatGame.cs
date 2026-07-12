using RumbleStreamCompanion.Core.Models.Chat;
using RumbleStreamCompanion.Core.Models.Events;

namespace RumbleStreamCompanion.Services.Chat.Games;

/// <summary>Result of feeding a chat message to a game: whether it won, and by whom.</summary>
internal readonly record struct GameChatResult(bool IsWinner, string? Winner);

/// <summary>
/// A chat game as a <b>synchronous</b> state machine. All async I/O (broadcasting, round
/// timers) lives in <c>ChatGameManager</c>, which is the only component with concurrency
/// concerns. Games expose the data the manager needs to assemble a
/// <see cref="GameStateSnapshot"/> (the manager adds the leaderboard + timing).
/// </summary>
internal interface IChatGame
{
    GameType Type { get; }

    /// <summary>Display prompt: the scrambled word / trivia question / prediction question.</summary>
    string Prompt { get; }

    /// <summary>Human answer reveal for end-of-round messages (empty for prediction).</summary>
    string AnswerReveal { get; }

    /// <summary>Prediction options (empty for scramble/trivia).</summary>
    IReadOnlyList<string> Options { get; }

    /// <summary>Prediction vote tallies, parallel to <see cref="Options"/> (empty otherwise).</summary>
    IReadOnlyList<int> Tallies { get; }

    /// <summary>
    /// Processes a chat message. Scramble/trivia win on a correct answer; prediction never
    /// wins via chat (it resolves manually).
    /// </summary>
    GameChatResult HandleChat(ChatMessageReceived message);
}
