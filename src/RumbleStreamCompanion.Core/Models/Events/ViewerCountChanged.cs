namespace RumbleStreamCompanion.Core.Models.Events;

/// <summary>
/// Emitted when the viewer count changes between polling cycles.
/// <see cref="OccurredAt"/> is set to the detection time.
/// </summary>
public sealed record ViewerCountChanged : StreamEvent
{
    public int Previous { get; init; }
    public int Current { get; init; }

    /// <inheritdoc />
    public override DateTimeOffset OccurredAt { get; init; }
}
