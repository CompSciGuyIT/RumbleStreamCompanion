using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Core.Interfaces;
using RumbleStreamCompanion.Core.Models.Alerts;
using RumbleStreamCompanion.Core.Models.Events;

namespace RumbleStreamCompanion.Services;

/// <summary>
/// Evaluates incoming <see cref="StreamEvent"/> objects against configured <see cref="AlertRule"/>
/// definitions and dispatches resulting <see cref="AlertAction"/> objects to
/// <see cref="IOverlayHost"/> (push the fired alert to the alert overlay) and
/// <see cref="IObsBridge"/> (fire OBS automation actions).
///
/// Rules are evaluated in definition order. Each rule tracks its own cooldown
/// independently. Priority ordering across a poll cycle is no longer done here — the
/// alert overlay maintains a client-side priority queue and is fed the server-configured
/// priority via the <c>AlertTriggered</c> message, so the <see cref="AlertRule"/> config
/// (durations, priorities, cooldowns, MinAmountCents) is the single source of truth.
/// </summary>
public sealed class AlertEngine : IAlertEngine
{
    private readonly IOverlayHost _overlayHost;
    private readonly IObsBridge _obsBridge;
    private readonly IOptionsMonitor<AlertRuleOptions> _options;
    private readonly ILogger<AlertEngine> _logger;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Tracks the last time each rule (keyed by rule index) fired, for cooldown enforcement.
    /// Using <see cref="ConcurrentDictionary{TKey,TValue}"/> for thread safety — the polling
    /// loop may overlap with manual test triggers.
    /// </summary>
    private readonly ConcurrentDictionary<int, DateTimeOffset> _lastFiredAt = new();

    public AlertEngine(
        IOverlayHost overlayHost,
        IObsBridge obsBridge,
        IOptionsMonitor<AlertRuleOptions> options,
        ILogger<AlertEngine> logger,
        TimeProvider timeProvider)
    {
        _overlayHost = overlayHost;
        _obsBridge = obsBridge;
        _options = options;
        _logger = logger;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Convenience constructor that defaults to <see cref="TimeProvider.System"/>.
    /// </summary>
    public AlertEngine(
        IOverlayHost overlayHost,
        IObsBridge obsBridge,
        IOptionsMonitor<AlertRuleOptions> options,
        ILogger<AlertEngine> logger)
        : this(overlayHost, obsBridge, options, logger, TimeProvider.System)
    {
    }

    /// <inheritdoc />
    public async Task EvaluateAsync(StreamEvent streamEvent, CancellationToken cancellationToken)
    {
        try
        {
            var rules = _options.CurrentValue.Rules;
            var eventTypeName = streamEvent.GetType().Name;
            var now = _timeProvider.GetUtcNow();

            for (var i = 0; i < rules.Count; i++)
            {
                var rule = rules[i];

                if (!rule.Enabled)
                    continue;

                if (!string.Equals(rule.EventType, eventTypeName, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!PassesFilter(rule, streamEvent))
                    continue;

                if (!PassesCooldown(i, rule, now))
                {
                    _logger.LogDebug(
                        "Rule {Index} ({EventType}) skipped — cooldown active. Remaining: {RemainingMs}ms",
                        i, rule.EventType, RemainingCooldownMs(i, rule, now));
                    continue;
                }

                // Rule matches — record the firing time and produce an action.
                _lastFiredAt[i] = now;

                var action = new AlertAction
                {
                    RuleEventType = rule.EventType,
                    TriggerEvent = streamEvent,
                    OverlayDurationMs = rule.OverlayDurationMs,
                    ObsActions = rule.ObsActions.AsReadOnly(),
                    Priority = rule.Priority
                };

                _logger.LogInformation(
                    "Alert rule fired: {EventType} (priority {Priority}, overlay {DurationMs}ms, {ObsCount} OBS actions)",
                    rule.EventType, rule.Priority, rule.OverlayDurationMs, rule.ObsActions.Count);

                await DispatchAsync(action, cancellationToken);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "AlertEngine.EvaluateAsync failed for event {EventType}",
                streamEvent.GetType().Name);
        }
    }

    /// <summary>
    /// Checks event-type-specific filters (e.g. <see cref="AlertRule.MinAmountCents"/>
    /// for <see cref="RantReceived"/> events).
    /// </summary>
    private static bool PassesFilter(AlertRule rule, StreamEvent streamEvent)
    {
        // MinAmountCents filter applies only to RantReceived events.
        if (rule.MinAmountCents is { } minCents && streamEvent is RantReceived rant)
        {
            return rant.AmountCents >= minCents;
        }

        return true;
    }

    /// <summary>
    /// Returns <see langword="true"/> if enough time has elapsed since this rule last fired
    /// (or if it has never fired).
    /// </summary>
    private bool PassesCooldown(int ruleIndex, AlertRule rule, DateTimeOffset now)
    {
        if (rule.CooldownMs <= 0)
            return true;

        if (!_lastFiredAt.TryGetValue(ruleIndex, out var lastFired))
            return true;

        return (now - lastFired).TotalMilliseconds >= rule.CooldownMs;
    }

    /// <summary>
    /// Returns the remaining cooldown in milliseconds for a rule, or 0 if cooldown has expired.
    /// </summary>
    private long RemainingCooldownMs(int ruleIndex, AlertRule rule, DateTimeOffset now)
    {
        if (rule.CooldownMs <= 0)
            return 0;

        if (!_lastFiredAt.TryGetValue(ruleIndex, out var lastFired))
            return 0;

        var elapsed = (now - lastFired).TotalMilliseconds;
        var remaining = rule.CooldownMs - elapsed;
        return remaining > 0 ? (long)remaining : 0;
    }

    /// <summary>
    /// Dispatches an <see cref="AlertAction"/> to <see cref="IOverlayHost"/> and <see cref="IObsBridge"/>.
    /// Each dispatch step is caught and logged — dispatch never throws.
    /// </summary>
    private async Task DispatchAsync(AlertAction action, CancellationToken cancellationToken)
    {
        try
        {
            // Push the fired alert (with its rule-configured priority + duration) to the
            // alert overlay.
            await _overlayHost.BroadcastAlertAsync(action, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to broadcast alert to overlays for {EventType}",
                action.RuleEventType);
        }

        // Execute each configured OBS action.
        foreach (var obsActionStr in action.ObsActions)
        {
            try
            {
                var parts = obsActionStr.Split(':', 2);
                var actionName = parts[0];
                var targetName = parts.Length > 1 ? parts[1] : string.Empty;

                await _obsBridge.ExecuteAsync(actionName, targetName, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to execute OBS action '{ObsAction}' for {EventType}",
                    obsActionStr, action.RuleEventType);
            }
        }
    }
}
