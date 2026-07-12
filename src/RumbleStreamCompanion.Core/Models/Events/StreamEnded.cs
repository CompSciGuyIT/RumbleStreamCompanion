namespace RumbleStreamCompanion.Core.Models.Events;

/// <summary>
/// Emitted when an active livestream is detected as no longer live.
/// <see cref="OccurredAt"/> is set to the detection time.
/// </summary>
public sealed record StreamEnded : StreamEvent
{
    public string StreamId { get; init; } = string.Empty;

    /// <summary>The total duration of the stream session.</summary>
    public TimeSpan Duration { get; init; }

    /// <inheritdoc />
    public override DateTimeOffset OccurredAt { get; init; }
}
