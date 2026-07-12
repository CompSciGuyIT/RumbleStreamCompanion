namespace RumbleStreamCompanion.Core.Models.Events;

/// <summary>
/// Emitted when a livestream transitions from offline to live.
/// <see cref="OccurredAt"/> is set from the stream's <c>created_on</c> timestamp.
/// </summary>
public sealed record StreamStarted : StreamEvent
{
    public string StreamId { get; init; } = string.Empty;
    public string? Title { get; init; }
    public string? Category { get; init; }

    /// <inheritdoc />
    public override DateTimeOffset OccurredAt { get; init; }
}
