namespace RumbleStreamCompanion.Core.Models.Chat;

/// <summary>
/// A poll's current state, broadcast as a <c>PollStateChanged</c> message and returned by
/// the chat-state REST endpoint. A poll is streamer-driven Q&amp;A voting, distinct from a
/// Prediction game (which has winners and points); the two can run simultaneously.
/// </summary>
public sealed record PollSnapshot
{
    public required string Question { get; init; }
    public required IReadOnlyList<string> Options { get; init; }
    public required IReadOnlyList<int> Tallies { get; init; }
    public required int TotalVotes { get; init; }

    /// <summary>False in the final "Ended" broadcast.</summary>
    public required bool IsActive { get; init; }

    public DateTimeOffset? StartedAt { get; init; }
}

/// <summary>The final result of an ended poll.</summary>
public sealed record PollResult
{
    public required string Question { get; init; }
    public required IReadOnlyList<string> Options { get; init; }
    public required IReadOnlyList<int> Tallies { get; init; }
    public required int TotalVotes { get; init; }

    /// <summary>1-based winning option; ties resolve to the lowest index.</summary>
    public required int WinningOption { get; init; }
}
