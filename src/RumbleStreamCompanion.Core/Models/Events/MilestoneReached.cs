namespace RumbleStreamCompanion.Core.Models.Events;

/// <summary>
/// Emitted when a numeric milestone threshold is crossed (e.g. 100 followers, 1000 viewers).
/// <see cref="OccurredAt"/> is set to the detection time.
/// </summary>
public sealed record MilestoneReached : StreamEvent
{
    /// <summary>
    /// Identifies the type of milestone, e.g. "Followers", "Viewers", "Subscribers".
    /// </summary>
    public string MilestoneType { get; init; } = string.Empty;

    /// <summary>The threshold value that was crossed.</summary>
    public int Threshold { get; init; }

    /// <inheritdoc />
    public override DateTimeOffset OccurredAt { get; init; }
}
