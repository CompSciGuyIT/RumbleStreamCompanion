using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Core.Models.Events;
using RumbleStreamCompanion.Services;
using RumbleStreamCompanion.Services.Chat.Commands;
using RumbleStreamCompanion.Services.Tests.TestDoubles;
using Xunit;

namespace RumbleStreamCompanion.Services.Tests.Chat;

public class CommandTests
{
    private static SessionStore NewStore()
        => new(Options.Create(new SessionOptions { MaxChatRetained = 2000, MaxErrorLogEntries = 200 }),
               NullLogger<SessionStore>.Instance);

    private static ChatMessageReceived Msg(string user = "Viewer") => new()
    {
        Username = user,
        Text = "!x",
        Badges = [],
        OccurredAt = DateTimeOffset.UtcNow
    };

    private static void StartStream(SessionStore store)
        => store.ProcessEvent(new StreamStarted { StreamId = "s1", Title = "T", OccurredAt = DateTimeOffset.UtcNow });

    // ── UptimeCommand ────────────────────────────────────────────────

    [Fact]
    public async Task UptimeCommand_Offline_ReturnsOfflineText()
    {
        var cmd = new UptimeCommand(NewStore());
        var result = await cmd.ExecuteAsync(Msg(), "", CancellationToken.None);
        result.Should().Be("Stream is offline.");
    }

    [Fact]
    public async Task UptimeCommand_Live_ReturnsUptimeText()
    {
        var store = NewStore();
        StartStream(store);
        var cmd = new UptimeCommand(store);

        var result = await cmd.ExecuteAsync(Msg(), "", CancellationToken.None);

        result.Should().StartWith("Stream has been live for ");
    }

    [Theory]
    [InlineData(0, 0, 0, "0m")]
    [InlineData(0, 0, 45, "45m")]
    [InlineData(0, 2, 3, "2h 3m")]
    [InlineData(1, 2, 3, "1d 2h 3m")]
    public void UptimeCommand_FormatUptime_OmitsZeroLeadingUnits(int d, int h, int m, string expected)
    {
        var ts = new TimeSpan(d, h, m, 0);
        UptimeCommand.FormatUptime(ts).Should().Be(expected);
    }

    // ── ViewersCommand ───────────────────────────────────────────────

    [Fact]
    public async Task ViewersCommand_Offline_ReturnsOfflineText()
    {
        var cmd = new ViewersCommand(NewStore());
        var result = await cmd.ExecuteAsync(Msg(), "", CancellationToken.None);
        result.Should().Be("Stream is offline.");
    }

    [Fact]
    public async Task ViewersCommand_ReportsCurrentAndPeak()
    {
        var store = NewStore();
        StartStream(store);
        store.ProcessEvent(new ViewerCountChanged { Previous = 0, Current = 40, OccurredAt = DateTimeOffset.UtcNow });
        store.ProcessEvent(new ViewerCountChanged { Previous = 40, Current = 25, OccurredAt = DateTimeOffset.UtcNow });
        var cmd = new ViewersCommand(store);

        var result = await cmd.ExecuteAsync(Msg(), "", CancellationToken.None);

        result.Should().Be("25 watching now (peak 40)");
    }

    // ── HypeCommand ──────────────────────────────────────────────────

    [Fact]
    public async Task HypeCommand_IncrementsAndBroadcasts()
    {
        var store = NewStore();
        StartStream(store);
        var overlay = new FakeOverlayHost();
        var cmd = new HypeCommand(store, overlay);

        var result = await cmd.ExecuteAsync(Msg(), "", CancellationToken.None);

        result.Should().Be("🔥 Hype level: 1!");
        store.HypeCount.Should().Be(1);
        overlay.HypeCounts.Should().ContainSingle().Which.Should().Be(1);
    }

    [Fact]
    public async Task HypeCommand_NoSession_ReturnsZeroLevel_NoIncrement()
    {
        var store = NewStore();
        var overlay = new FakeOverlayHost();
        var cmd = new HypeCommand(store, overlay);

        var result = await cmd.ExecuteAsync(Msg(), "", CancellationToken.None);

        result.Should().Be("🔥 Hype level: 0!");
        store.HypeCount.Should().Be(0);
    }
}
