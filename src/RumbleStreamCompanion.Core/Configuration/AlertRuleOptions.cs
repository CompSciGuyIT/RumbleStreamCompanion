namespace RumbleStreamCompanion.Core.Configuration;

/// <summary>
/// Container for all alert rule definitions.
/// Bind from the <c>appsettings.json</c> section named <see cref="SectionName"/>.
/// </summary>
public sealed class AlertRuleOptions
{
    public const string SectionName = "AlertRules";

    /// <summary>The list of configured alert rules, evaluated in order.</summary>
    public List<AlertRule> Rules { get; set; } = [];
}

/// <summary>
/// A single alert rule that maps a stream event type to overlay and OBS actions.
/// </summary>
public sealed class AlertRule
{
    /// <summary>
    /// The fully-qualified or short name of the <see cref="Models.Events.StreamEvent"/>
    /// subtype this rule applies to, e.g. <c>"FollowerAdded"</c> or <c>"RantReceived"</c>.
    /// </summary>
    public string EventType { get; set; } = string.Empty;

    /// <summary>When <see langword="false"/> this rule is skipped during evaluation.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// How long the overlay alert should remain visible, in milliseconds.
    /// </summary>
    public int OverlayDurationMs { get; set; } = 5000;

    /// <summary>
    /// OBS action names to execute when this rule fires (e.g. scene names or source commands).
    /// Format: <c>"ActionName:TargetName"</c>.
    /// </summary>
    public List<string> ObsActions { get; set; } = [];

    /// <summary>
    /// Minimum rant amount in cents required to trigger this rule.
    /// <see langword="null"/> means no minimum — applicable only to <c>"RantReceived"</c> rules.
    /// </summary>
    public int? MinAmountCents { get; set; } = null;

    /// <summary>
    /// Minimum time in milliseconds between consecutive firings of this rule.
    /// Prevents rapid-fire alerts for the same event type. Default: 0 (no cooldown).
    /// </summary>
    public int CooldownMs { get; set; } = 0;

    /// <summary>
    /// Priority for queue ordering when multiple events arrive in the same poll cycle.
    /// Higher value means higher priority. Rants default to 100, subscribers/gifted subs to 75,
    /// followers to 50. If two rules have the same priority, they execute in rule-list order.
    /// </summary>
    public int Priority { get; set; } = 50;
}
