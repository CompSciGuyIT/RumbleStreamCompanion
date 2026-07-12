using RumbleStreamCompanion.Core.Models.Events;

namespace RumbleStreamCompanion.Core.Models.Alerts;

/// <summary>
/// Represents a single alert action produced by the <see cref="Interfaces.IAlertEngine"/>
/// when an <see cref="StreamEvent"/> matches a configured rule.
/// Downstream consumers execute the overlay push and/or OBS automation.
/// </summary>
public sealed record AlertAction
{
    /// <summary>The rule's event type name that triggered this action.</summary>
    public string RuleEventType { get; init; } = string.Empty;

    /// <summary>The original <see cref="StreamEvent"/> that triggered the rule.</summary>
    public StreamEvent TriggerEvent { get; init; } = null!;

    /// <summary>How long the overlay alert should remain visible, in milliseconds.</summary>
    public int OverlayDurationMs { get; init; }

    /// <summary>
    /// OBS action strings to execute, in <c>"ActionName:TargetName"</c> format.
    /// Empty when no OBS actions are configured for this rule.
    /// </summary>
    public IReadOnlyList<string> ObsActions { get; init; } = [];

    /// <summary>
    /// The priority of the matched rule. Used for ordering when multiple actions
    /// are produced from events in the same poll cycle.
    /// </summary>
    public int Priority { get; init; }
}
