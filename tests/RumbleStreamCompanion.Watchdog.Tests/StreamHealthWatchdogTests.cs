using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Core.Models.Diagnostics;
using RumbleStreamCompanion.Core.Models.Events;
using RumbleStreamCompanion.Core.Models.Session;
using RumbleStreamCompanion.Overlay;
using RumbleStreamCompanion.Services;

namespace RumbleStreamCompanion.Watchdog.Tests;

// ═══════════════════════════════════════════════════════════════════════════
// PollHealthTracker Tests
// ═══════════════════════════════════════════════════════════════════════════

public class PollHealthTrackerTests
{
    private readonly FakeTimeProvider _time = new();
    private readonly PollHealthTracker _tracker;

    public PollHealthTrackerTests()
    {
        _tracker = new PollHealthTracker(
            _time,
            NullLogger<PollHealthTracker>.Instance);
    }

    [Fact]
    public void InitialState_NoSuccessTime_ZeroFailures()
    {
        _tracker.LastSuccessTime.Should().BeNull();
        _tracker.ConsecutiveFailures.Should().Be(0);
    }

    [Fact]
    public void RecordSuccess_SetsTimestampAndResetsFailures()
    {
        _time.SetUtcNow(new DateTimeOffset(2026, 4, 20, 12, 0, 0, TimeSpan.Zero));
        _tracker.RecordFailure();
        _tracker.RecordFailure();

        _tracker.RecordSuccess();

        _tracker.LastSuccessTime.Should().Be(_time.GetUtcNow());
        _tracker.ConsecutiveFailures.Should().Be(0);
    }

    [Fact]
    public void RecordFailure_IncrementsCounter()
    {
        _tracker.RecordFailure();
        _tracker.RecordFailure();
        _tracker.RecordFailure();

        _tracker.ConsecutiveFailures.Should().Be(3);
        _tracker.LastSuccessTime.Should().BeNull("no success has been recorded");
    }

    [Fact]
    public void Reset_ClearsAll()
    {
        _time.SetUtcNow(new DateTimeOffset(2026, 4, 20, 12, 0, 0, TimeSpan.Zero));
        _tracker.RecordSuccess();
        _tracker.RecordFailure();

        _tracker.Reset();

        _tracker.LastSuccessTime.Should().BeNull();
        _tracker.ConsecutiveFailures.Should().Be(0);
    }
}

// ═══════════════════════════════════════════════════════════════════════════
// ObsBridgeAccessor Tests
// ═══════════════════════════════════════════════════════════════════════════

public class ObsBridgeAccessorTests
{
    [Fact]
    public void DefaultConstructor_ReportsDisconnected()
    {
        var accessor = new ObsBridgeAccessor();

        accessor.IsConnected.Should().BeFalse();
        accessor.LastPingTime.Should().BeNull();
    }

    [Fact]
    public void DelegatingConstructor_ForwardsValues()
    {
        var pingTime = new DateTimeOffset(2026, 4, 20, 12, 0, 0, TimeSpan.Zero);
        var accessor = new ObsBridgeAccessor(() => true, () => pingTime);

        accessor.IsConnected.Should().BeTrue();
        accessor.LastPingTime.Should().Be(pingTime);
    }
}

// ═══════════════════════════════════════════════════════════════════════════
// StreamHealthWatchdog Tests
// ═══════════════════════════════════════════════════════════════════════════

public class StreamHealthWatchdogTests
{
    private readonly FakeTimeProvider _time = new();
    private readonly PollHealthTracker _pollTracker;
    private readonly SessionStore _sessionStore;
    private readonly OverlayHost _overlayHost;
    private readonly WatchdogOptions _watchdogOptions;
    private readonly ObsOptions _obsOptions;
    private bool _obsIsConnected;
    private readonly ObsBridgeAccessor _obsAccessor;
    private readonly StreamHealthWatchdog _watchdog;

    public StreamHealthWatchdogTests()
    {
        _time.SetUtcNow(new DateTimeOffset(2026, 4, 20, 12, 0, 0, TimeSpan.Zero));

        _pollTracker = new PollHealthTracker(_time, NullLogger<PollHealthTracker>.Instance);

        var sessionOpts = Options.Create(new SessionOptions
        {
            MaxErrorLogEntries = 200,
            MaxChatRetained = 2000,
            MilestoneFollowerInterval = 50,
            MilestoneSubscriberInterval = 10
        });
        _sessionStore = new SessionStore(sessionOpts, NullLogger<SessionStore>.Instance);

        var wsHandler = new WebSocketHandler(NullLogger<WebSocketHandler>.Instance);
        _overlayHost = new OverlayHost(wsHandler, NullLogger<OverlayHost>.Instance);

        _watchdogOptions = new WatchdogOptions
        {
            IntervalSeconds = 10,
            StalePollThresholdSeconds = 15,
            ConsecutiveFailureThreshold = 3
        };

        _obsOptions = new ObsOptions { Enabled = false };

        _obsIsConnected = false;
        _obsAccessor = new ObsBridgeAccessor(
            () => _obsIsConnected,
            () => _obsIsConnected ? _time.GetUtcNow() : null);

        _watchdog = new StreamHealthWatchdog(
            _pollTracker,
            _sessionStore,
            _overlayHost,
            _obsAccessor,
            CreateWatchdogMonitor(),
            CreateObsMonitor(),
            _time,
            NullLogger<StreamHealthWatchdog>.Instance);
    }

    // ── Poll Staleness ──────────────────────────────────────────────────

    [Fact]
    public void RunChecks_NoActiveSession_NoEntries()
    {
        // No session started — watchdog should do nothing.
        _watchdog.RunChecks();

        _sessionStore.CurrentSession.Should().BeNull();
    }

    [Fact]
    public void RunChecks_PollStale_AddsWarning()
    {
        StartSession();
        _pollTracker.RecordSuccess();

        // Advance past the staleness threshold.
        _time.Advance(TimeSpan.FromSeconds(20));

        _watchdog.RunChecks();

        var entry = _sessionStore.CurrentSession!.ErrorLog
            .Should().ContainSingle().Subject;

        entry.Severity.Should().Be(DiagnosticSeverity.Warning);
        entry.Category.Should().Be(DiagnosticCategory.WatchdogAlert);
        entry.Message.Should().Contain("stale");
    }

    [Fact]
    public void RunChecks_PollStale_ThenRecovers_AddsRestoredEntry()
    {
        StartSession();
        _pollTracker.RecordSuccess();
        _time.Advance(TimeSpan.FromSeconds(20));
        _watchdog.RunChecks(); // → stale warning

        // Simulate a new successful poll.
        _pollTracker.RecordSuccess();
        _watchdog.RunChecks(); // → recovery

        _sessionStore.CurrentSession!.ErrorLog.Should().HaveCount(2);

        var recovered = _sessionStore.CurrentSession.ErrorLog[1];
        recovered.Severity.Should().Be(DiagnosticSeverity.Info);
        recovered.Category.Should().Be(DiagnosticCategory.ConnectionRestored);
        recovered.Message.Should().Contain("recovered");
    }

    [Fact]
    public void RunChecks_PollStale_DoesNotRepeatOnConsecutiveCycles()
    {
        StartSession();
        _pollTracker.RecordSuccess();
        _time.Advance(TimeSpan.FromSeconds(20));

        _watchdog.RunChecks();
        _watchdog.RunChecks();
        _watchdog.RunChecks();

        // Only one entry — edge detection prevents repeats.
        _sessionStore.CurrentSession!.ErrorLog.Should().ContainSingle();
    }

    // ── Consecutive Failures ────────────────────────────────────────────

    [Fact]
    public void RunChecks_ConsecutiveFailures_AtThreshold_AddsError()
    {
        StartSession();

        _pollTracker.RecordFailure();
        _pollTracker.RecordFailure();
        _pollTracker.RecordFailure();

        _watchdog.RunChecks();

        var entry = _sessionStore.CurrentSession!.ErrorLog
            .Should().ContainSingle().Subject;

        entry.Severity.Should().Be(DiagnosticSeverity.Error);
        entry.Category.Should().Be(DiagnosticCategory.WatchdogAlert);
        entry.Message.Should().Contain("3 consecutive failures");
    }

    [Fact]
    public void RunChecks_ConsecutiveFailures_ThenRecovers()
    {
        StartSession();

        _pollTracker.RecordFailure();
        _pollTracker.RecordFailure();
        _pollTracker.RecordFailure();
        _watchdog.RunChecks(); // → error

        _pollTracker.RecordSuccess(); // resets to 0
        _watchdog.RunChecks(); // → restored

        _sessionStore.CurrentSession!.ErrorLog.Should().HaveCount(2);

        var restored = _sessionStore.CurrentSession.ErrorLog[1];
        restored.Severity.Should().Be(DiagnosticSeverity.Info);
        restored.Category.Should().Be(DiagnosticCategory.ConnectionRestored);
        restored.Message.Should().Contain("restored");
    }

    [Fact]
    public void RunChecks_BelowThreshold_NoEntry()
    {
        StartSession();

        _pollTracker.RecordFailure();
        _pollTracker.RecordFailure(); // Only 2, threshold is 3.

        _watchdog.RunChecks();

        _sessionStore.CurrentSession!.ErrorLog.Should().BeEmpty();
    }

    // ── OBS Connection ──────────────────────────────────────────────────

    [Fact]
    public void RunChecks_ObsEnabled_NotConnected_AddsConnectionLost()
    {
        _obsOptions.Enabled = true;
        StartSession();
        _obsIsConnected = false;

        _watchdog.RunChecks();

        var entry = _sessionStore.CurrentSession!.ErrorLog
            .Should().ContainSingle().Subject;

        entry.Severity.Should().Be(DiagnosticSeverity.Warning);
        entry.Category.Should().Be(DiagnosticCategory.ConnectionLost);
        entry.Message.Should().Contain("OBS WebSocket connection lost");
    }

    [Fact]
    public void RunChecks_ObsEnabled_Disconnected_ThenReconnects()
    {
        _obsOptions.Enabled = true;
        StartSession();
        _obsIsConnected = false;
        _watchdog.RunChecks(); // → disconnected warning

        _obsIsConnected = true;
        _watchdog.RunChecks(); // → reconnected info

        _sessionStore.CurrentSession!.ErrorLog.Should().HaveCount(2);

        var reconnected = _sessionStore.CurrentSession.ErrorLog[1];
        reconnected.Severity.Should().Be(DiagnosticSeverity.Info);
        reconnected.Category.Should().Be(DiagnosticCategory.ConnectionRestored);
        reconnected.Message.Should().Contain("OBS WebSocket reconnected");
    }

    [Fact]
    public void RunChecks_ObsDisabled_NoConnectionCheck()
    {
        _obsOptions.Enabled = false;
        StartSession();
        _obsIsConnected = false;

        _watchdog.RunChecks();

        _sessionStore.CurrentSession!.ErrorLog.Should().BeEmpty();
    }

    // ── Session Integrity ───────────────────────────────────────────────

    [Fact]
    public void RunChecks_SessionEndedBeforeStarted_AddsCritical()
    {
        StartSession();

        // Corrupt the session: set EndedAt before StartedAt.
        _sessionStore.CurrentSession!.EndedAt =
            _sessionStore.CurrentSession.StartedAt!.Value.AddMinutes(-5);

        _watchdog.RunChecks();

        var entry = _sessionStore.CurrentSession.ErrorLog
            .Should().ContainSingle().Subject;

        entry.Severity.Should().Be(DiagnosticSeverity.Critical);
        entry.Category.Should().Be(DiagnosticCategory.WatchdogAlert);
        entry.Message.Should().Contain("EndedAt is before StartedAt");
    }

    [Fact]
    public void RunChecks_SessionIntegrityError_DoesNotRepeat()
    {
        StartSession();
        _sessionStore.CurrentSession!.EndedAt =
            _sessionStore.CurrentSession.StartedAt!.Value.AddMinutes(-5);

        _watchdog.RunChecks();
        _watchdog.RunChecks();
        _watchdog.RunChecks();

        _sessionStore.CurrentSession.ErrorLog.Should().ContainSingle();
    }

    // ── Combined Scenario ───────────────────────────────────────────────

    [Fact]
    public void RunChecks_MultipleDegradations_RecordsAll()
    {
        _obsOptions.Enabled = true;
        StartSession();

        // Stale poll.
        _pollTracker.RecordSuccess();
        _time.Advance(TimeSpan.FromSeconds(20));

        // Consecutive failures.
        _pollTracker.RecordFailure();
        _pollTracker.RecordFailure();
        _pollTracker.RecordFailure();

        // OBS disconnected.
        _obsIsConnected = false;

        _watchdog.RunChecks();

        // Expect: stale + consecutive + OBS = 3 entries.
        _sessionStore.CurrentSession!.ErrorLog.Should().HaveCount(3);
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    private void StartSession()
    {
        _sessionStore.ProcessEvent(new StreamStarted
        {
            StreamId = "test-stream",
            Title = "Test Stream",
            Category = "Gaming",
            OccurredAt = _time.GetUtcNow()
        });
    }

    private IOptionsMonitor<WatchdogOptions> CreateWatchdogMonitor()
    {
        var monitor = Substitute.For<IOptionsMonitor<WatchdogOptions>>();
        monitor.CurrentValue.Returns(_ => _watchdogOptions);
        return monitor;
    }

    private IOptionsMonitor<ObsOptions> CreateObsMonitor()
    {
        var monitor = Substitute.For<IOptionsMonitor<ObsOptions>>();
        monitor.CurrentValue.Returns(_ => _obsOptions);
        return monitor;
    }
}

// ═══════════════════════════════════════════════════════════════════════════
// FakeTimeProvider — shared test double
// ═══════════════════════════════════════════════════════════════════════════

public sealed class FakeTimeProvider : TimeProvider
{
    private DateTimeOffset _utcNow = DateTimeOffset.UtcNow;

    public void SetUtcNow(DateTimeOffset value) => _utcNow = value;
    public void Advance(TimeSpan delta) => _utcNow += delta;

    public override DateTimeOffset GetUtcNow() => _utcNow;
}
