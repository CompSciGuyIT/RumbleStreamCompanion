namespace RumbleStreamCompanion.Core.Models.Events;

/// <summary>
/// Emitted when a monitored API feature transitions between healthy and degraded states.
/// <see cref="OccurredAt"/> equals <see cref="DetectedAt"/>.
/// </summary>
public sealed record ApiHealthChanged : StreamEvent
{
    /// <summary>The API feature or subsystem whose health changed.</summary>
    public string Feature { get; init; } = string.Empty;

    public bool IsHealthy { get; init; }

    /// <summary>Human-readable explanation of the health change.</summary>
    public string Reason { get; init; } = string.Empty;

    public DateTimeOffset DetectedAt { get; init; }

    /// <inheritdoc />
    public override DateTimeOffset OccurredAt
    {
        get => DetectedAt;
        init => DetectedAt = value;
    }
}
