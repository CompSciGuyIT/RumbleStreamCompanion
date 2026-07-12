using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Core.Models.Chat;
using RumbleStreamCompanion.Core.Models.Events;
using RumbleStreamCompanion.Services.Chat.Games;
using RumbleStreamCompanion.Services.Tests.TestDoubles;
using Xunit;

namespace RumbleStreamCompanion.Services.Tests.Chat.Games;

public class ChatGameManagerTests
{
    private readonly FakeOverlayHost _overlay = new();
    private readonly ChatGameOptions _opts = new()
    {
        Enabled = true, RoundSeconds = 60, PointsPerWin = 10, MaxLeaderboardEntries = 10
    };

    private ChatGameManager Create(string scrambleWord = "neon", TriviaQuestion? trivia = null)
    {
        var words = new ScrambleWordProvider(new[] { scrambleWord });
        var questions = new TriviaQuestionProvider(new[]
        {
            trivia ?? new TriviaQuestion { Question = "Q?", Answer = "yes" }
        });
        var monitor = Substitute.For<IOptionsMonitor<ChatGameOptions>>();
        monitor.CurrentValue.Returns(_ => _opts);
        return new ChatGameManager(questions, words, _overlay, monitor, TimeProvider.System, NullLogger<ChatGameManager>.Instance);
    }

    private static ChatMessageReceived Msg(string text, string user = "player") => new()
    {
        Username = user, Text = text, Badges = [], OccurredAt = DateTimeOffset.UtcNow
    };

    [Fact]
    public async Task StartGame_BroadcastsRunningSnapshot()
    {
        var mgr = Create();
        var ok = await mgr.StartGameAsync(GameType.WordScramble, "mod", null, CancellationToken.None);

        ok.Should().BeTrue();
        _overlay.GameStates.Should().ContainSingle();
        _overlay.GameStates.TryPeek(out var snap).Should().BeTrue();
        snap!.GameType.Should().Be(GameType.WordScramble);
        snap.Phase.Should().Be(GamePhase.Running);
    }

    [Fact]
    public async Task StartGame_WhileActive_EndsPreviousFirst()
    {
        var mgr = Create();
        await mgr.StartGameAsync(GameType.WordScramble, "mod", null, CancellationToken.None);
        await mgr.StartGameAsync(GameType.Trivia, "mod", null, CancellationToken.None);

        var states = _overlay.GameStates.ToArray();
        states.Should().HaveCount(3); // Running(scramble), Ended(scramble), Running(trivia)
        states[0].Phase.Should().Be(GamePhase.Running);
        states[1].Phase.Should().Be(GamePhase.Ended);
        states[2].Phase.Should().Be(GamePhase.Running);
        states[2].GameType.Should().Be(GameType.Trivia);
    }

    [Fact]
    public async Task CorrectAnswer_AwardsPoints_UpdatesLeaderboard_EndsGame()
    {
        var mgr = Create(scrambleWord: "neon");
        await mgr.StartGameAsync(GameType.WordScramble, "mod", null, CancellationToken.None);

        await mgr.HandleChatAsync(Msg("neon", "winner"), CancellationToken.None);

        var last = _overlay.GameStates.Last();
        last.Phase.Should().Be(GamePhase.Ended);
        last.Winners.Should().Equal("winner");
        last.Message.Should().Contain("NEON");
        last.Leaderboard.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Username = "winner", Points = 10 });

        // Game is over — a further answer does nothing.
        mgr.CurrentState.GameType.Should().Be(GameType.None);
    }

    [Fact]
    public async Task RoundTimeout_EndsGame_RevealsAnswer()
    {
        var mgr = Create(scrambleWord: "pixel");
        await mgr.StartGameAsync(GameType.WordScramble, "mod", null, CancellationToken.None);

        await mgr.ForceRoundTimeoutAsync();

        var last = _overlay.GameStates.Last();
        last.Phase.Should().Be(GamePhase.Ended);
        last.Message.Should().Contain("PIXEL");
        mgr.CurrentState.GameType.Should().Be(GameType.None);
    }

    [Fact]
    public async Task Prediction_Vote_Resolve_AwardsAllWinners()
    {
        var mgr = Create();
        await mgr.StartGameAsync(GameType.Prediction, "mod", "Who wins? | Red | Blue", CancellationToken.None);

        await mgr.SubmitPredictionAsync("alice", 2, CancellationToken.None);
        await mgr.SubmitPredictionAsync("bob", 2, CancellationToken.None);
        await mgr.SubmitPredictionAsync("carol", 1, CancellationToken.None);

        var resolved = await mgr.ResolvePredictionAsync(2, CancellationToken.None);

        resolved.Should().BeTrue();
        var board = mgr.CurrentState.Leaderboard.ToDictionary(e => e.Username, e => e.Points);
        board.Should().ContainKey("alice").WhoseValue.Should().Be(10);
        board.Should().ContainKey("bob").WhoseValue.Should().Be(10);
        board.Should().NotContainKey("carol");
    }

    [Fact]
    public async Task OnStreamEnded_ClearsLeaderboard_EndsGame()
    {
        var mgr = Create(scrambleWord: "loot");
        await mgr.StartGameAsync(GameType.WordScramble, "mod", null, CancellationToken.None);
        await mgr.HandleChatAsync(Msg("loot", "winner"), CancellationToken.None); // gains points

        await mgr.OnStreamEndedAsync(CancellationToken.None);

        mgr.CurrentState.GameType.Should().Be(GameType.None);
        mgr.CurrentState.Leaderboard.Should().BeEmpty();
    }

    [Fact]
    public async Task GamesDisabled_StartReturnsFalse()
    {
        _opts.Enabled = false;
        var mgr = Create();
        (await mgr.StartGameAsync(GameType.WordScramble, "mod", null, CancellationToken.None)).Should().BeFalse();
        _overlay.GameStates.Should().BeEmpty();
    }

    [Fact]
    public async Task Prediction_ParseFailure_ReturnsFalse_NoBroadcast()
    {
        var mgr = Create();
        (await mgr.StartGameAsync(GameType.Prediction, "mod", "no options here", CancellationToken.None)).Should().BeFalse();
        _overlay.GameStates.Should().BeEmpty();
    }
}
