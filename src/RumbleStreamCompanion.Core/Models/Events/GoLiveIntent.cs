namespace RumbleStreamCompanion.Core.Models.Events;

/// <summary>
/// Human-initiated "about to go live" signal (contracts §8.4).
/// Emitted via the dashboard button or hotkey, flows through the EventForwarder
/// to Sentinel as <c>rsc.golive.intent</c>, triggering preflight checks.
/// </summary>
public sealed record GoLiveIntent : StreamEvent
{
    /// <inheritdoc />
    public override DateTimeOffset OccurredAt { get; init; }
}
