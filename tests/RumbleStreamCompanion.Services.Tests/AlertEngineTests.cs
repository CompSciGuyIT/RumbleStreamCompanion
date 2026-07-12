using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Core.Interfaces;
using RumbleStreamCompanion.Core.Models.Alerts;
using RumbleStreamCompanion.Core.Models.Events;
using RumbleStreamCompanion.Services;

namespace RumbleStreamCompanion.Services.Tests;

public class AlertEngineTests
{
    private readonly IOverlayHost _overlayHost;
    private readonly IObsBridge _obsBridge;
    private readonly FakeTimeProvider _timeProvider;
    private readonly AlertRuleOptions _ruleOptions;
    private readonly IOptionsMonitor<AlertRuleOptions> _optionsMonitor;

    public AlertEngineTests()
    {
        _overlayHost = Substitute.For<IOverlayHost>();
        _obsBridge = Substitute.For<IObsBridge>();
        _timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 4, 20, 12, 0, 0, TimeSpan.Zero));
        _ruleOptions = new AlertRuleOptions { Rules = [] };
        _optionsMonitor = Substitute.For<IOptionsMonitor<AlertRuleOptions>>();
        _optionsMonitor.CurrentValue.Returns(_ => _ruleOptions);
    }

    private AlertEngine CreateEngine()
    {
        return new AlertEngine(
            _overlayHost,
            _obsBridge,
            _optionsMonitor,
            NullLogger<AlertEngine>.Instance,
            _timeProvider);
    }

    // -----------------------------------------------------------------------
    // Basic rule matching — alerts now dispatch via BroadcastAlertAsync, which
    // carries the rule-configured eventType/priority/duration on the AlertAction.
    // -----------------------------------------------------------------------

    [Fact]
    public async Task Evaluate_MatchingRule_BroadcastsAlert_WithRuleMetadata()
    {
        // Arrange
        _ruleOptions.Rules.Add(new AlertRule
        {
            EventType = "FollowerAdded",
            Enabled = true,
            OverlayDurationMs = 6000,
            Priority = 50
        });

        var engine = CreateEngine();
        var follower = new FollowerAdded
        {
            Username = "TestUser",
            FollowedOn = _timeProvider.GetUtcNow()
        };

        // Act
        await engine.EvaluateAsync(follower, CancellationToken.None);

        // Assert — the fired action carries the trigger event + rule metadata.
        await _overlayHost.Received(1).BroadcastAlertAsync(
            Arg.Is<AlertAction>(a =>
                a.TriggerEvent == follower &&
                a.RuleEventType == "FollowerAdded" &&
                a.Priority == 50 &&
                a.OverlayDurationMs == 6000),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Evaluate_NoMatchingRule_DoesNotBroadcast()
    {
        // Arrange — rule is for SubscriberAdded, not FollowerAdded
        _ruleOptions.Rules.Add(new AlertRule
        {
            EventType = "SubscriberAdded",
            Enabled = true,
            OverlayDurationMs = 8000
        });

        var engine = CreateEngine();
        var follower = new FollowerAdded
        {
            Username = "TestUser",
            FollowedOn = _timeProvider.GetUtcNow()
        };

        // Act
        await engine.EvaluateAsync(follower, CancellationToken.None);

        // Assert
        await _overlayHost.DidNotReceive().BroadcastAlertAsync(
            Arg.Any<AlertAction>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Evaluate_DisabledRule_DoesNotFire()
    {
        // Arrange
        _ruleOptions.Rules.Add(new AlertRule
        {
            EventType = "FollowerAdded",
            Enabled = false,
            OverlayDurationMs = 6000
        });

        var engine = CreateEngine();
        var follower = new FollowerAdded
        {
            Username = "TestUser",
            FollowedOn = _timeProvider.GetUtcNow()
        };

        // Act
        await engine.EvaluateAsync(follower, CancellationToken.None);

        // Assert
        await _overlayHost.DidNotReceive().BroadcastAlertAsync(
            Arg.Any<AlertAction>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Evaluate_EventTypeMatching_IsCaseInsensitive()
    {
        // Arrange
        _ruleOptions.Rules.Add(new AlertRule
        {
            EventType = "followeradded",  // lower case
            Enabled = true,
            OverlayDurationMs = 6000
        });

        var engine = CreateEngine();
        var follower = new FollowerAdded
        {
            Username = "TestUser",
            FollowedOn = _timeProvider.GetUtcNow()
        };

        // Act
        await engine.EvaluateAsync(follower, CancellationToken.None);

        // Assert
        await _overlayHost.Received(1).BroadcastAlertAsync(
            Arg.Any<AlertAction>(),
            Arg.Any<CancellationToken>());
    }

    // -----------------------------------------------------------------------
    // OBS action dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public async Task Evaluate_RuleWithObsActions_ExecutesEachAction()
    {
        // Arrange
        _ruleOptions.Rules.Add(new AlertRule
        {
            EventType = "RantReceived",
            Enabled = true,
            OverlayDurationMs = 10000,
            ObsActions = ["RefreshBrowserSourceCache:AlertOverlay", "ShowSceneItem:RantScene:RantCard"]
        });

        var engine = CreateEngine();
        var rant = new RantReceived
        {
            Username = "BigSpender",
            AmountCents = 500,
            AmountDollars = 5m,
            Message = "Great stream!",
            OccurredAt = _timeProvider.GetUtcNow()
        };

        // Act
        await engine.EvaluateAsync(rant, CancellationToken.None);

        // Assert
        await _obsBridge.Received(1).ExecuteAsync(
            "RefreshBrowserSourceCache", "AlertOverlay", Arg.Any<CancellationToken>());
        await _obsBridge.Received(1).ExecuteAsync(
            "ShowSceneItem", "RantScene:RantCard", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Evaluate_RuleWithNoObsActions_SkipsObsBridge()
    {
        // Arrange
        _ruleOptions.Rules.Add(new AlertRule
        {
            EventType = "FollowerAdded",
            Enabled = true,
            OverlayDurationMs = 6000,
            ObsActions = []
        });

        var engine = CreateEngine();
        var follower = new FollowerAdded
        {
            Username = "TestUser",
            FollowedOn = _timeProvider.GetUtcNow()
        };

        // Act
        await engine.EvaluateAsync(follower, CancellationToken.None);

        // Assert
        await _obsBridge.DidNotReceive().ExecuteAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // -----------------------------------------------------------------------
    // MinAmountCents filter (rant threshold)
    // -----------------------------------------------------------------------

    [Fact]
    public async Task Evaluate_RantBelowThreshold_DoesNotFire()
    {
        // Arrange — rule requires at least $50 (5000 cents)
        _ruleOptions.Rules.Add(new AlertRule
        {
            EventType = "RantReceived",
            Enabled = true,
            MinAmountCents = 5000,
            OverlayDurationMs = 15000,
            Priority = 100
        });

        var engine = CreateEngine();
        var rant = new RantReceived
        {
            Username = "SmallDonor",
            AmountCents = 200,
            AmountDollars = 2m,
            Message = "Hi!",
            OccurredAt = _timeProvider.GetUtcNow()
        };

        // Act
        await engine.EvaluateAsync(rant, CancellationToken.None);

        // Assert
        await _overlayHost.DidNotReceive().BroadcastAlertAsync(
            Arg.Any<AlertAction>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Evaluate_RantAtExactThreshold_Fires()
    {
        // Arrange
        _ruleOptions.Rules.Add(new AlertRule
        {
            EventType = "RantReceived",
            Enabled = true,
            MinAmountCents = 5000,
            OverlayDurationMs = 15000,
            Priority = 100
        });

        var engine = CreateEngine();
        var rant = new RantReceived
        {
            Username = "ExactDonor",
            AmountCents = 5000,
            AmountDollars = 50m,
            Message = "Exactly 50!",
            OccurredAt = _timeProvider.GetUtcNow()
        };

        // Act
        await engine.EvaluateAsync(rant, CancellationToken.None);

        // Assert
        await _overlayHost.Received(1).BroadcastAlertAsync(
            Arg.Is<AlertAction>(a => a.TriggerEvent == rant),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Evaluate_RantAboveThreshold_Fires()
    {
        // Arrange
        _ruleOptions.Rules.Add(new AlertRule
        {
            EventType = "RantReceived",
            Enabled = true,
            MinAmountCents = 5000,
            OverlayDurationMs = 15000,
            Priority = 100
        });

        var engine = CreateEngine();
        var rant = new RantReceived
        {
            Username = "GenerousDonor",
            AmountCents = 10000,
            AmountDollars = 100m,
            Message = "Here is a hundred!",
            OccurredAt = _timeProvider.GetUtcNow()
        };

        // Act
        await engine.EvaluateAsync(rant, CancellationToken.None);

        // Assert
        await _overlayHost.Received(1).BroadcastAlertAsync(
            Arg.Is<AlertAction>(a => a.TriggerEvent == rant),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Evaluate_MinAmountCents_DoesNotAffectNonRantEvents()
    {
        // Arrange — MinAmountCents set, but event is FollowerAdded, not RantReceived.
        // The filter should only apply to RantReceived events.
        _ruleOptions.Rules.Add(new AlertRule
        {
            EventType = "FollowerAdded",
            Enabled = true,
            MinAmountCents = 5000,
            OverlayDurationMs = 6000
        });

        var engine = CreateEngine();
        var follower = new FollowerAdded
        {
            Username = "TestUser",
            FollowedOn = _timeProvider.GetUtcNow()
        };

        // Act
        await engine.EvaluateAsync(follower, CancellationToken.None);

        // Assert — should fire because MinAmountCents filter only applies to RantReceived
        await _overlayHost.Received(1).BroadcastAlertAsync(
            Arg.Any<AlertAction>(),
            Arg.Any<CancellationToken>());
    }

    // -----------------------------------------------------------------------
    // Cooldown enforcement
    // -----------------------------------------------------------------------

    [Fact]
    public async Task Evaluate_WithinCooldown_SecondEventSuppressed()
    {
        // Arrange
        _ruleOptions.Rules.Add(new AlertRule
        {
            EventType = "FollowerAdded",
            Enabled = true,
            OverlayDurationMs = 6000,
            CooldownMs = 2000
        });

        var engine = CreateEngine();
        var follower1 = new FollowerAdded { Username = "User1", FollowedOn = _timeProvider.GetUtcNow() };
        var follower2 = new FollowerAdded { Username = "User2", FollowedOn = _timeProvider.GetUtcNow() };

        // Act — fire first, then advance only 1 second (within 2s cooldown)
        await engine.EvaluateAsync(follower1, CancellationToken.None);
        _timeProvider.Advance(TimeSpan.FromMilliseconds(1000));
        await engine.EvaluateAsync(follower2, CancellationToken.None);

        // Assert — only the first event should have been broadcast
        await _overlayHost.Received(1).BroadcastAlertAsync(
            Arg.Any<AlertAction>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Evaluate_AfterCooldownExpires_SecondEventFires()
    {
        // Arrange
        _ruleOptions.Rules.Add(new AlertRule
        {
            EventType = "FollowerAdded",
            Enabled = true,
            OverlayDurationMs = 6000,
            CooldownMs = 2000
        });

        var engine = CreateEngine();
        var follower1 = new FollowerAdded { Username = "User1", FollowedOn = _timeProvider.GetUtcNow() };
        var follower2 = new FollowerAdded { Username = "User2", FollowedOn = _timeProvider.GetUtcNow() };

        // Act — fire first, advance past cooldown, fire second
        await engine.EvaluateAsync(follower1, CancellationToken.None);
        _timeProvider.Advance(TimeSpan.FromMilliseconds(2001));
        await engine.EvaluateAsync(follower2, CancellationToken.None);

        // Assert — both should have been broadcast
        await _overlayHost.Received(2).BroadcastAlertAsync(
            Arg.Any<AlertAction>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Evaluate_ZeroCooldown_AlwaysFires()
    {
        // Arrange
        _ruleOptions.Rules.Add(new AlertRule
        {
            EventType = "RantReceived",
            Enabled = true,
            OverlayDurationMs = 10000,
            CooldownMs = 0,
            Priority = 100
        });

        var engine = CreateEngine();

        // Act — fire three rants in rapid succession (no time advance)
        for (var i = 0; i < 3; i++)
        {
            await engine.EvaluateAsync(new RantReceived
            {
                Username = $"Ranter{i}",
                AmountCents = 100,
                AmountDollars = 1m,
                Message = $"Rant {i}",
                OccurredAt = _timeProvider.GetUtcNow()
            }, CancellationToken.None);
        }

        // Assert — all three should fire
        await _overlayHost.Received(3).BroadcastAlertAsync(
            Arg.Any<AlertAction>(),
            Arg.Any<CancellationToken>());
    }

    // -----------------------------------------------------------------------
    // Multiple rules for same event type (e.g. rant + rant-above-threshold)
    // -----------------------------------------------------------------------

    [Fact]
    public async Task Evaluate_MultipleRulesForSameEventType_BothCanFire()
    {
        // Arrange — one rule for any rant, another for rants above $50
        _ruleOptions.Rules.Add(new AlertRule
        {
            EventType = "RantReceived",
            Enabled = true,
            OverlayDurationMs = 10000,
            Priority = 80
        });
        _ruleOptions.Rules.Add(new AlertRule
        {
            EventType = "RantReceived",
            Enabled = true,
            MinAmountCents = 5000,
            OverlayDurationMs = 20000,
            Priority = 100
        });

        var engine = CreateEngine();
        var bigRant = new RantReceived
        {
            Username = "BigSpender",
            AmountCents = 10000,
            AmountDollars = 100m,
            Message = "Big rant!",
            OccurredAt = _timeProvider.GetUtcNow()
        };

        // Act
        await engine.EvaluateAsync(bigRant, CancellationToken.None);

        // Assert — both rules match and fire
        await _overlayHost.Received(2).BroadcastAlertAsync(
            Arg.Is<AlertAction>(a => a.TriggerEvent == bigRant),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Evaluate_MultipleRulesForSameEventType_OnlyMatchingFilterFires()
    {
        // Arrange — one rule for any rant, another for rants above $50
        _ruleOptions.Rules.Add(new AlertRule
        {
            EventType = "RantReceived",
            Enabled = true,
            OverlayDurationMs = 10000,
            Priority = 80
        });
        _ruleOptions.Rules.Add(new AlertRule
        {
            EventType = "RantReceived",
            Enabled = true,
            MinAmountCents = 5000,
            OverlayDurationMs = 20000,
            Priority = 100
        });

        var engine = CreateEngine();
        var smallRant = new RantReceived
        {
            Username = "SmallSpender",
            AmountCents = 200,
            AmountDollars = 2m,
            Message = "Small rant",
            OccurredAt = _timeProvider.GetUtcNow()
        };

        // Act
        await engine.EvaluateAsync(smallRant, CancellationToken.None);

        // Assert — only the first (no filter) rule fires; the threshold rule does not
        await _overlayHost.Received(1).BroadcastAlertAsync(
            Arg.Is<AlertAction>(a => a.TriggerEvent == smallRant),
            Arg.Any<CancellationToken>());
    }

    // -----------------------------------------------------------------------
    // All event types match their rule name
    // -----------------------------------------------------------------------

    [Theory]
    [InlineData("StreamStarted")]
    [InlineData("StreamEnded")]
    [InlineData("FollowerAdded")]
    [InlineData("SubscriberAdded")]
    [InlineData("GiftedSubReceived")]
    [InlineData("RantReceived")]
    [InlineData("MilestoneReached")]
    [InlineData("ApiHealthChanged")]
    public async Task Evaluate_AllEventTypes_MatchByName(string eventTypeName)
    {
        // Arrange
        _ruleOptions.Rules.Add(new AlertRule
        {
            EventType = eventTypeName,
            Enabled = true,
            OverlayDurationMs = 5000
        });

        var engine = CreateEngine();
        var now = _timeProvider.GetUtcNow();
        StreamEvent evt = eventTypeName switch
        {
            "StreamStarted" => new StreamStarted { StreamId = "s1", OccurredAt = now },
            "StreamEnded" => new StreamEnded { StreamId = "s1", Duration = TimeSpan.FromHours(1), OccurredAt = now },
            "FollowerAdded" => new FollowerAdded { Username = "u1", FollowedOn = now },
            "SubscriberAdded" => new SubscriberAdded { Username = "u1", AmountCents = 500, AmountDollars = 5m, SubscribedOn = now },
            "GiftedSubReceived" => new GiftedSubReceived { PurchasedBy = "u1", TotalGifts = 5, RemainingGifts = 3, VideoId = 1, OccurredAt = now },
            "RantReceived" => new RantReceived { Username = "u1", AmountCents = 100, AmountDollars = 1m, Message = "hi", OccurredAt = now },
            "MilestoneReached" => new MilestoneReached { MilestoneType = "Followers", Threshold = 100, OccurredAt = now },
            "ApiHealthChanged" => new ApiHealthChanged { Feature = "Chat", IsHealthy = false, Reason = "timeout", DetectedAt = now },
            _ => throw new ArgumentException($"Unknown event type: {eventTypeName}")
        };

        // Act
        await engine.EvaluateAsync(evt, CancellationToken.None);

        // Assert
        await _overlayHost.Received(1).BroadcastAlertAsync(
            Arg.Any<AlertAction>(),
            Arg.Any<CancellationToken>());
    }

    // -----------------------------------------------------------------------
    // Error handling — AlertEngine should never throw
    // -----------------------------------------------------------------------

    [Fact]
    public async Task Evaluate_OverlayHostThrows_DoesNotPropagate()
    {
        // Arrange
        _ruleOptions.Rules.Add(new AlertRule
        {
            EventType = "FollowerAdded",
            Enabled = true,
            OverlayDurationMs = 6000
        });

        _overlayHost.BroadcastAlertAsync(Arg.Any<AlertAction>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("WebSocket failure")));

        var engine = CreateEngine();
        var follower = new FollowerAdded { Username = "u1", FollowedOn = _timeProvider.GetUtcNow() };

        // Act & Assert — should not throw
        var act = async () => await engine.EvaluateAsync(follower, CancellationToken.None);
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Evaluate_ObsBridgeThrows_DoesNotPropagate()
    {
        // Arrange
        _ruleOptions.Rules.Add(new AlertRule
        {
            EventType = "RantReceived",
            Enabled = true,
            OverlayDurationMs = 10000,
            ObsActions = ["ShowSceneItem:TestScene:TestItem"]
        });

        _obsBridge.ExecuteAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("OBS not connected")));

        var engine = CreateEngine();
        var rant = new RantReceived
        {
            Username = "u1",
            AmountCents = 100,
            AmountDollars = 1m,
            Message = "hi",
            OccurredAt = _timeProvider.GetUtcNow()
        };

        // Act & Assert — should not throw
        var act = async () => await engine.EvaluateAsync(rant, CancellationToken.None);
        await act.Should().NotThrowAsync();
    }

    // -----------------------------------------------------------------------
    // Cooldown is per-rule, not per-event-type
    // -----------------------------------------------------------------------

    [Fact]
    public async Task Evaluate_CooldownIsPerRule_NotPerEventType()
    {
        // Arrange — two rules for the same event type with different cooldowns
        _ruleOptions.Rules.Add(new AlertRule
        {
            EventType = "RantReceived",
            Enabled = true,
            OverlayDurationMs = 10000,
            CooldownMs = 5000,
            Priority = 80
        });
        _ruleOptions.Rules.Add(new AlertRule
        {
            EventType = "RantReceived",
            Enabled = true,
            MinAmountCents = 5000,
            OverlayDurationMs = 20000,
            CooldownMs = 0,    // No cooldown on the threshold rule
            Priority = 100
        });

        var engine = CreateEngine();

        // First rant: $100 — both rules fire
        var bigRant = new RantReceived
        {
            Username = "BigSpender",
            AmountCents = 10000,
            AmountDollars = 100m,
            Message = "Big!",
            OccurredAt = _timeProvider.GetUtcNow()
        };
        await engine.EvaluateAsync(bigRant, CancellationToken.None);

        // Advance only 1 second (within 5s cooldown of rule 0)
        _timeProvider.Advance(TimeSpan.FromMilliseconds(1000));

        // Second rant: $100 — rule 0 should be on cooldown, rule 1 should fire
        var bigRant2 = new RantReceived
        {
            Username = "AnotherSpender",
            AmountCents = 10000,
            AmountDollars = 100m,
            Message = "More!",
            OccurredAt = _timeProvider.GetUtcNow()
        };
        await engine.EvaluateAsync(bigRant2, CancellationToken.None);

        // Assert — rule 0 fired once (first call), rule 1 fired twice (no cooldown)
        // Total: 3 (2 for first event from both rules, 1 for second event from rule 1 only)
        await _overlayHost.Received(3).BroadcastAlertAsync(
            Arg.Any<AlertAction>(),
            Arg.Any<CancellationToken>());
    }

    // -----------------------------------------------------------------------
    // Options reloads (IOptionsMonitor hot-reload)
    // -----------------------------------------------------------------------

    [Fact]
    public async Task Evaluate_OptionsReload_PicksUpNewRules()
    {
        // Arrange — start with no rules
        var engine = CreateEngine();
        var follower = new FollowerAdded { Username = "u1", FollowedOn = _timeProvider.GetUtcNow() };

        // Act — evaluate with no rules
        await engine.EvaluateAsync(follower, CancellationToken.None);
        await _overlayHost.DidNotReceive().BroadcastAlertAsync(Arg.Any<AlertAction>(), Arg.Any<CancellationToken>());

        // Now add a rule (simulating hot-reload)
        _ruleOptions.Rules.Add(new AlertRule
        {
            EventType = "FollowerAdded",
            Enabled = true,
            OverlayDurationMs = 6000
        });

        // Act — evaluate again, should now match
        await engine.EvaluateAsync(follower, CancellationToken.None);

        // Assert
        await _overlayHost.Received(1).BroadcastAlertAsync(
            Arg.Any<AlertAction>(),
            Arg.Any<CancellationToken>());
    }
}

/// <summary>
/// A simple fake <see cref="TimeProvider"/> for deterministic testing.
/// Implements only <see cref="GetUtcNow"/> and <see cref="Advance"/>.
/// </summary>
public sealed class FakeTimeProvider : TimeProvider
{
    private DateTimeOffset _utcNow;

    public FakeTimeProvider(DateTimeOffset startUtcNow)
    {
        _utcNow = startUtcNow;
    }

    public override DateTimeOffset GetUtcNow() => _utcNow;

    /// <summary>Advances the fake clock by the specified amount.</summary>
    public void Advance(TimeSpan amount)
    {
        _utcNow = _utcNow.Add(amount);
    }
}
