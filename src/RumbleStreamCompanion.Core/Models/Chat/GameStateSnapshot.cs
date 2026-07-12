namespace RumbleStreamCompanion.Core.Models.Chat;

/// <summary>A single leaderboard row: a player and their accumulated points.</summary>
public sealed record LeaderboardEntry
{
    public required string Username { get; init; }
    public required int Points { get; init; }
}

/// <summary>
/// The full state of the chat-games subsystem at a point in time, broadcast to the game
/// overlay + dashboard as a <c>GameStateChanged</c> message. Serialized camelCase with
/// string enums by the existing WS/API serializer options.
/// </summary>
public sealed record GameStateSnapshot
{
    public required GameType GameType { get; init; }
    public required GamePhase Phase { get; init; }

    /// <summary>Scrambled word / trivia question / prediction question.</summary>
    public string? Prompt { get; init; }

    /// <summary>Prediction options (empty for other games).</summary>
    public IReadOnlyList<string> Options { get; init; } = [];

    /// <summary>Prediction vote counts, parallel to <see cref="Options"/>.</summary>
    public IReadOnlyList<int> Tallies { get; init; } = [];

    public IReadOnlyList<string> Winners { get; init; } = [];

    /// <summary>Human line, e.g. "GamerTag wins! The word was NEON (+10 pts)" / "Time's up! Answer: ...".</summary>
    public string? Message { get; init; }

    public DateTimeOffset? StartedAt { get; init; }

    /// <summary>StartedAt + RoundSeconds for timed games; null for prediction.</summary>
    public DateTimeOffset? EndsAt { get; init; }

    public IReadOnlyList<LeaderboardEntry> Leaderboard { get; init; } = [];
}
