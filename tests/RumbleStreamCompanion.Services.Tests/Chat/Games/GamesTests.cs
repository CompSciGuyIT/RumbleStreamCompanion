using FluentAssertions;
using RumbleStreamCompanion.Core.Models.Chat;
using RumbleStreamCompanion.Core.Models.Events;
using RumbleStreamCompanion.Services.Chat.Games;
using Xunit;

namespace RumbleStreamCompanion.Services.Tests.Chat.Games;

public class WordScrambleGameTests
{
    private static ChatMessageReceived Msg(string text) => new()
    {
        Username = "player", Text = text, Badges = [], OccurredAt = DateTimeOffset.UtcNow
    };

    [Fact]
    public void Scramble_KeepsSameLetters_AndUsuallyDiffers()
    {
        var game = new WordScrambleGame(new ScrambleWordProvider(new[] { "companion" }));

        game.Word.Should().Be("companion");
        string.Concat(game.Scrambled.OrderBy(c => c))
            .Should().Be(string.Concat("companion".OrderBy(c => c))); // same multiset of letters
        game.Scrambled.Should().NotBe("companion"); // distinct-letter-rich word: shuffled differs
        game.Prompt.Should().Contain(game.Scrambled.ToUpperInvariant());
    }

    [Theory]
    [InlineData("stream")]
    [InlineData("STREAM")]
    [InlineData("  Stream  ")]
    public void CorrectAnswer_AnyCaseOrWhitespace_Wins(string answer)
    {
        var game = new WordScrambleGame(new ScrambleWordProvider(new[] { "stream" }));
        var result = game.HandleChat(Msg(answer));
        result.IsWinner.Should().BeTrue();
        result.Winner.Should().Be("player");
    }

    [Fact]
    public void WrongAnswer_DoesNotWin()
    {
        var game = new WordScrambleGame(new ScrambleWordProvider(new[] { "stream" }));
        game.HandleChat(Msg("nope")).IsWinner.Should().BeFalse();
    }
}

public class TriviaGameTests
{
    private static ChatMessageReceived Msg(string text) => new()
    {
        Username = "player", Text = text, Badges = [], OccurredAt = DateTimeOffset.UtcNow
    };

    private static TriviaGame Make() => new(new TriviaQuestionProvider(new[]
    {
        new TriviaQuestion { Question = "Capital of France?", Answer = "Paris", AcceptableAnswers = ["paris, france"] }
    }));

    [Theory]
    [InlineData("Paris")]
    [InlineData("paris")]
    [InlineData("  PARIS ")]
    [InlineData("paris, france")]
    public void PrimaryAndAcceptableAnswers_WinCaseInsensitively(string answer)
    {
        Make().HandleChat(Msg(answer)).IsWinner.Should().BeTrue();
    }

    [Fact]
    public void WrongAnswer_DoesNotWin()
    {
        Make().HandleChat(Msg("London")).IsWinner.Should().BeFalse();
    }

    [Fact]
    public void RevealContainsAnswer()
    {
        Make().AnswerReveal.Should().Contain("Paris");
    }
}

public class PredictionGameTests
{
    [Fact]
    public void Parses_QuestionAndOptions()
    {
        var game = PredictionGame.Create("Who wins? | Red | Blue");
        game.Should().NotBeNull();
        game!.Question.Should().Be("Who wins?");
        game.Options.Should().Equal("Red", "Blue");
    }

    [Fact]
    public void Rejects_FewerThanTwoOptions()
    {
        PredictionGame.Create("Only a question").Should().BeNull();
        PredictionGame.Create("Q | onlyone").Should().BeNull();
        PredictionGame.Create(null).Should().BeNull();
    }

    [Fact]
    public void Revote_ReplacesChoice()
    {
        var game = PredictionGame.Create("Q | A | B")!;
        game.RecordVote("u1", 1);
        game.RecordVote("u1", 2); // revote
        game.Tallies.Should().Equal(0, 1);
    }

    [Fact]
    public void Resolve_ReturnsExactlyTheWinnersWhoPickedIt()
    {
        var game = PredictionGame.Create("Q | A | B")!;
        game.RecordVote("alice", 1);
        game.RecordVote("bob", 2);
        game.RecordVote("carol", 2);

        var winners = game.Resolve(2);
        winners.Should().BeEquivalentTo("bob", "carol");
    }

    [Fact]
    public void HandleChat_NeverWins()
    {
        var game = PredictionGame.Create("Q | A | B")!;
        game.HandleChat(new ChatMessageReceived { Username = "u", Text = "A", Badges = [], OccurredAt = DateTimeOffset.UtcNow })
            .IsWinner.Should().BeFalse();
    }
}
