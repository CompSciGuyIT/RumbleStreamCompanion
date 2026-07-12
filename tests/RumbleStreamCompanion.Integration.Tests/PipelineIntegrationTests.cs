using System.Diagnostics;
using System.Threading.Channels;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Core.Models.Alerts;
using RumbleStreamCompanion.Core.Models.Events;
using RumbleStreamCompanion.Obs;
using RumbleStreamCompanion.Services;
using RumbleStreamCompanion.Services.EventBus;
using RumbleStreamCompanion.Services.Tests.TestDoubles;

namespace RumbleStreamCompanion.Integration.Tests;

/// <summary>
/// End-to-end regression lock on A.1 (the severed pipeline). Wires a real channel →
/// <see cref="EventBroadcaster"/> → the two consumer services (<see cref="OverlayFanoutService"/>
/// and <see cref="AlertEvaluationService"/>) → a real <see cref="AlertEngine"/>, writes one
/// event, and asserts BOTH the raw overlay broadcast AND the alert dispatch happened.
/// If the pipeline is ever silently severed again, this test fails.
/// </summary>
public class PipelineIntegrationTests
{
    [Fact]
    public async Task Event_FlowsThrough_Broadcaster_ToOverlayFanout_And_AlertDispatch()
    {
        // Real in-process channel (same shape as Program.cs: multi-writer, single-reader).
        var channel = Channel.CreateUnbounded<StreamEvent>(new UnboundedChannelOptions
        {
            SingleWriter = false,
            SingleReader = true
        });

        var broadcaster = new EventBroadcaster(channel.Reader, NullLogger<EventBroadcaster>.Instance);
        var overlayHost = new FakeOverlayHost();
        var obsBridge = new NullObsBridge(NullLogger<NullObsBridge>.Instance);

        // One enabled rule for FollowerAdded so exactly one alert should fire.
        var ruleOptions = new AlertRuleOptions
        {
            Rules =
            [
                new AlertRule
                {
                    EventType = "FollowerAdded",
                    Enabled = true,
                    Priority = 50,
                    OverlayDurationMs = 6000
                }
            ]
        };
        var alertEngine = new AlertEngine(
            overlayHost,
            obsBridge,
            new StaticOptionsMonitor<AlertRuleOptions>(ruleOptions),
            NullLogger<AlertEngine>.Instance);

        // Consumers subscribe in their constructors — construct them BEFORE starting the
        // broadcaster, mirroring the Program.cs registration order.
        var overlayFanout = new OverlayFanoutService(
            broadcaster, overlayHost, NullLogger<OverlayFanoutService>.Instance);
        var alertEval = new AlertEvaluationService(
            broadcaster, alertEngine, NullLogger<AlertEvaluationService>.Instance);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        // Start the consumers first, then the broadcaster (registration order).
        await overlayFanout.StartAsync(cts.Token);
        await alertEval.StartAsync(cts.Token);
        await broadcaster.StartAsync(cts.Token);

        try
        {
            // Fire one event.
            var follower = new FollowerAdded { Username = "IntegrationTester", FollowedOn = DateTimeOffset.UtcNow };
            await channel.Writer.WriteAsync(follower, cts.Token);

            // Await both effects with a timeout.
            await WaitForAsync(
                () => !overlayHost.Events.IsEmpty && !overlayHost.Alerts.IsEmpty,
                TimeSpan.FromSeconds(5));

            // The overlay fan-out saw the raw event...
            Assert.True(overlayHost.Events.TryPeek(out var rawEvent));
            Assert.IsType<FollowerAdded>(rawEvent);
            Assert.Same(follower, rawEvent);

            // ...and the alert engine dispatched exactly one AlertTriggered for it.
            Assert.Single(overlayHost.Alerts);
            Assert.True(overlayHost.Alerts.TryPeek(out var alert));
            Assert.Same(follower, alert!.TriggerEvent);
            Assert.Equal("FollowerAdded", alert.RuleEventType);
            Assert.Equal(50, alert.Priority);
        }
        finally
        {
            await broadcaster.StopAsync(CancellationToken.None);
            await alertEval.StopAsync(CancellationToken.None);
            await overlayFanout.StopAsync(CancellationToken.None);
        }
    }

    private static async Task WaitForAsync(Func<bool> condition, TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            if (condition())
                return;
            await Task.Delay(20);
        }

        Assert.True(condition(), "Timed out waiting for the pipeline to deliver the event.");
    }

    /// <summary>Minimal <see cref="IOptionsMonitor{T}"/> returning a fixed value (no reload).</summary>
    private sealed class StaticOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue { get; } = value;
        public T Get(string? name) => CurrentValue;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }
}
