using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using RumbleStreamCompanion.Services.Chat;
using RumbleStreamCompanion.Services.Tests.TestDoubles;
using Xunit;

namespace RumbleStreamCompanion.Services.Tests.Chat;

public class PollServiceTests
{
    private readonly FakeOverlayHost _overlay = new();
    private readonly PollService _sut;

    public PollServiceTests()
    {
        _sut = new PollService(_overlay, TimeProvider.System, NullLogger<PollService>.Instance);
    }

    private static readonly string[] TwoOptions = ["A", "B"];

    [Fact]
    public async Task Start_ValidPoll_BroadcastsZeroedSnapshot()
    {
        var ok = await _sut.StartAsync("Next game?", TwoOptions, CancellationToken.None);
        ok.Should().BeTrue();
        _overlay.PollStates.Should().ContainSingle();
        _overlay.PollStates.TryPeek(out var snap).Should().BeTrue();
        snap!.IsActive.Should().BeTrue();
        snap.TotalVotes.Should().Be(0);
        snap.Tallies.Should().OnlyContain(t => t == 0);
    }

    [Fact]
    public async Task Start_Rejects_BlankQuestion_TooFew_TooMany_AndDoubleStart()
    {
        (await _sut.StartAsync("  ", TwoOptions, CancellationToken.None)).Should().BeFalse();
        (await _sut.StartAsync("Q", ["only one"], CancellationToken.None)).Should().BeFalse();
        (await _sut.StartAsync("Q", ["1", "2", "3", "4", "5", "6", "7"], CancellationToken.None)).Should().BeFalse();

        (await _sut.StartAsync("Q", TwoOptions, CancellationToken.None)).Should().BeTrue();
        (await _sut.StartAsync("Q2", TwoOptions, CancellationToken.None)).Should().BeFalse(); // already active
    }

    [Fact]
    public async Task Vote_ValidAndInvalid()
    {
        await _sut.StartAsync("Q", TwoOptions, CancellationToken.None);

        (await _sut.VoteAsync("u1", 1, CancellationToken.None)).Should().BeTrue();
        (await _sut.VoteAsync("u2", 3, CancellationToken.None)).Should().BeFalse(); // out of range
        (await _sut.VoteAsync("u2", 0, CancellationToken.None)).Should().BeFalse();
    }

    [Fact]
    public async Task Vote_Inactive_ReturnsFalse()
    {
        (await _sut.VoteAsync("u1", 1, CancellationToken.None)).Should().BeFalse();
    }

    [Fact]
    public async Task Vote_Revote_ReplacesTally()
    {
        await _sut.StartAsync("Q", TwoOptions, CancellationToken.None);
        await _sut.VoteAsync("u1", 1, CancellationToken.None);
        await _sut.VoteAsync("u1", 2, CancellationToken.None); // revote

        var snap = _sut.GetSnapshot();
        snap!.Tallies[0].Should().Be(0);
        snap.Tallies[1].Should().Be(1);
        snap.TotalVotes.Should().Be(1);
    }

    [Fact]
    public async Task Vote_BroadcastsPerVote()
    {
        await _sut.StartAsync("Q", TwoOptions, CancellationToken.None); // 1 broadcast
        await _sut.VoteAsync("u1", 1, CancellationToken.None);          // 2
        await _sut.VoteAsync("u2", 2, CancellationToken.None);          // 3
        _overlay.PollStates.Should().HaveCount(3);
    }

    [Fact]
    public async Task End_ComputesWinner_And_BroadcastsInactive()
    {
        await _sut.StartAsync("Q", ["A", "B"], CancellationToken.None);
        await _sut.VoteAsync("u1", 2, CancellationToken.None);
        await _sut.VoteAsync("u2", 2, CancellationToken.None);
        await _sut.VoteAsync("u3", 1, CancellationToken.None);

        var result = await _sut.EndAsync(CancellationToken.None);

        result.Should().NotBeNull();
        result!.WinningOption.Should().Be(2); // B has 2 votes
        result.TotalVotes.Should().Be(3);
        _overlay.PollStates.Last().IsActive.Should().BeFalse();
        _sut.GetSnapshot().Should().BeNull(); // cleared
    }

    [Fact]
    public async Task End_Tie_ResolvesToLowestIndex()
    {
        await _sut.StartAsync("Q", ["A", "B"], CancellationToken.None);
        await _sut.VoteAsync("u1", 1, CancellationToken.None);
        await _sut.VoteAsync("u2", 2, CancellationToken.None);

        var result = await _sut.EndAsync(CancellationToken.None);
        result!.WinningOption.Should().Be(1); // tie -> lowest index (option 1)
    }

    [Fact]
    public async Task End_NoActivePoll_ReturnsNull()
    {
        (await _sut.EndAsync(CancellationToken.None)).Should().BeNull();
    }
}
