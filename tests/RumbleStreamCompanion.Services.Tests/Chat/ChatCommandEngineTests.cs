using System.Threading.Channels;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Core.Interfaces;
using RumbleStreamCompanion.Core.Models.Events;
using RumbleStreamCompanion.Services.Chat;
using RumbleStreamCompanion.Services.EventBus;
using RumbleStreamCompanion.Services.Tests.TestDoubles;
using Xunit;

namespace RumbleStreamCompanion.Services.Tests.Chat;

public class ChatCommandEngineTests
{
    private readonly FakeOverlayHost _overlay = new();
    private readonly FakeChatGameManager _games = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 4, 20, 12, 0, 0, TimeSpan.Zero));
    private readonly ChatCommandOptions _opts = new()
    {
        Enabled = true,
        Prefix = "!",
        GlobalCooldownMs = 2000,
        PerUserCooldownMs = 10000,
        ModeratorBadges = ["admin", "moderator"],
        DisabledCommands = []
    };

    private sealed class StubCommand : IChatCommand
    {
        private readonly string? _response;
        private readonly Exception? _throws;
        public int ExecuteCount;

        public StubCommand(string name, string? response, bool modOnly = false, Exception? throws = null)
        {
            Name = name;
            _response = response;
            ModOnly = modOnly;
            _throws = throws;
        }

        public string Name { get; }
        public string Description => "stub";
        public bool ModOnly { get; }

        public Task<string?> ExecuteAsync(ChatMessageReceived message, string args, CancellationToken cancellationToken)
        {
            ExecuteCount++;
            if (_throws is not null) throw _throws;
            return Task.FromResult(_response);
        }
    }

    private ChatCommandEngine CreateEngine(params IChatCommand[] commands)
    {
        var broadcaster = new EventBroadcaster(
            Channel.CreateUnbounded<StreamEvent>().Reader, NullLogger<EventBroadcaster>.Instance);
        var monitor = Substitute.For<IOptionsMonitor<ChatCommandOptions>>();
        monitor.CurrentValue.Returns(_ => _opts);
        return new ChatCommandEngine(
            broadcaster, commands, _games, _overlay, monitor, _time, NullLogger<ChatCommandEngine>.Instance);
    }

    private static ChatMessageReceived Msg(string text, string user = "Viewer42", params string[] badges) => new()
    {
        Username = user,
        Text = text,
        Badges = badges,
        OccurredAt = DateTimeOffset.UtcNow
    };

    [Fact]
    public async Task Command_WithPrefix_Executes_AndBroadcastsResponse()
    {
        var cmd = new StubCommand("uptime", "Stream has been live for 1h 23m");
        var engine = CreateEngine(cmd);

        await engine.HandleEventAsync(Msg("!uptime"), CancellationToken.None);

        cmd.ExecuteCount.Should().Be(1);
        _overlay.CommandResponses.Should().HaveCount(1);
        _overlay.CommandResponses.TryPeek(out var resp).Should().BeTrue();
        resp!.Command.Should().Be("uptime");
        resp.RequestedBy.Should().Be("Viewer42");
        resp.Text.Should().Be("Stream has been live for 1h 23m");
    }

    [Fact]
    public async Task Text_WithoutPrefix_Ignored()
    {
        var cmd = new StubCommand("uptime", "x");
        var engine = CreateEngine(cmd);

        await engine.HandleEventAsync(Msg("uptime now please"), CancellationToken.None);

        cmd.ExecuteCount.Should().Be(0);
        _overlay.CommandResponses.Should().BeEmpty();
    }

    [Fact]
    public async Task UnknownCommand_Ignored_NoResponse()
    {
        var engine = CreateEngine(new StubCommand("uptime", "x"));

        await engine.HandleEventAsync(Msg("!doesnotexist"), CancellationToken.None);

        _overlay.CommandResponses.Should().BeEmpty();
    }

    [Fact]
    public async Task PerUserCooldown_Blocks_SecondInvocation()
    {
        var cmd = new StubCommand("uptime", "up");
        var engine = CreateEngine(cmd);

        await engine.HandleEventAsync(Msg("!uptime", "sameUser"), CancellationToken.None);
        _time.Advance(TimeSpan.FromMilliseconds(3000)); // past global (2s), within per-user (10s)
        await engine.HandleEventAsync(Msg("!uptime", "sameUser"), CancellationToken.None);

        _overlay.CommandResponses.Should().HaveCount(1);
    }

    [Fact]
    public async Task GlobalCooldown_Blocks_DifferentUser()
    {
        var cmd = new StubCommand("uptime", "up");
        var engine = CreateEngine(cmd);

        await engine.HandleEventAsync(Msg("!uptime", "userA"), CancellationToken.None);
        _time.Advance(TimeSpan.FromMilliseconds(500)); // within global 2s
        await engine.HandleEventAsync(Msg("!uptime", "userB"), CancellationToken.None);

        _overlay.CommandResponses.Should().HaveCount(1);
    }

    [Fact]
    public async Task CooldownExpired_Allows()
    {
        var cmd = new StubCommand("uptime", "up");
        var engine = CreateEngine(cmd);

        await engine.HandleEventAsync(Msg("!uptime", "sameUser"), CancellationToken.None);
        _time.Advance(TimeSpan.FromMilliseconds(11000)); // past per-user 10s
        await engine.HandleEventAsync(Msg("!uptime", "sameUser"), CancellationToken.None);

        _overlay.CommandResponses.Should().HaveCount(2);
    }

    [Fact]
    public async Task NullResponse_DoesNotArmCooldown()
    {
        var cmd = new StubCommand("poll", null);
        var engine = CreateEngine(cmd);

        await engine.HandleEventAsync(Msg("!poll", "u"), CancellationToken.None);
        // No time advance — if the cooldown had armed, this would be blocked; it must not.
        await engine.HandleEventAsync(Msg("!poll", "u"), CancellationToken.None);

        cmd.ExecuteCount.Should().Be(2);
        _overlay.CommandResponses.Should().BeEmpty();
    }

    [Fact]
    public async Task DisabledCommand_Ignored()
    {
        _opts.DisabledCommands = ["hype"];
        var cmd = new StubCommand("hype", "hype!");
        var engine = CreateEngine(cmd);

        await engine.HandleEventAsync(Msg("!hype"), CancellationToken.None);

        cmd.ExecuteCount.Should().Be(0);
        _overlay.CommandResponses.Should().BeEmpty();
    }

    [Fact]
    public async Task EngineDisabled_IgnoresCommands_ButStillForwardsChatToGames()
    {
        _opts.Enabled = false;
        var cmd = new StubCommand("uptime", "up");
        var engine = CreateEngine(cmd);

        await engine.HandleEventAsync(Msg("!uptime"), CancellationToken.None);

        cmd.ExecuteCount.Should().Be(0);
        _overlay.CommandResponses.Should().BeEmpty();
        _games.HandleChatCalls.Should().Be(1); // chat still forwarded to games
    }

    [Fact]
    public async Task ModOnly_NonModBadges_Ignored()
    {
        var cmd = new StubCommand("secret", "shh", modOnly: true);
        var engine = CreateEngine(cmd);

        await engine.HandleEventAsync(Msg("!secret", "viewer"), CancellationToken.None); // no badges

        cmd.ExecuteCount.Should().Be(0);
    }

    [Fact]
    public async Task ModOnly_AdminBadge_Allowed()
    {
        var cmd = new StubCommand("secret", "shh", modOnly: true);
        var engine = CreateEngine(cmd);

        await engine.HandleEventAsync(Msg("!secret", "mod", "admin"), CancellationToken.None);

        cmd.ExecuteCount.Should().Be(1);
        _overlay.CommandResponses.Should().HaveCount(1);
    }

    [Fact]
    public async Task ThrowingCommand_LoggedAndLoopContinues()
    {
        var boom = new StubCommand("boom", "x", throws: new InvalidOperationException("kaboom"));
        var ok = new StubCommand("uptime", "up");
        var engine = CreateEngine(boom, ok);

        await engine.HandleEventAsync(Msg("!boom"), CancellationToken.None); // throws internally, swallowed
        await engine.HandleEventAsync(Msg("!uptime"), CancellationToken.None); // still processes

        ok.ExecuteCount.Should().Be(1);
        _overlay.CommandResponses.Should().HaveCount(1);
    }

    [Fact]
    public async Task StreamEnded_CallsGameManagerReset()
    {
        var engine = CreateEngine();

        await engine.HandleEventAsync(new StreamEnded { StreamId = "s", Duration = TimeSpan.FromHours(1), OccurredAt = DateTimeOffset.UtcNow }, CancellationToken.None);

        _games.OnStreamEndedCalls.Should().Be(1);
    }

    [Fact]
    public void DuplicateCommandNames_ThrowOnConstruction()
    {
        var act = () => CreateEngine(new StubCommand("uptime", "a"), new StubCommand("uptime", "b"));
        act.Should().Throw<InvalidOperationException>();
    }
}
