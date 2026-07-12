using System.Collections.Concurrent;
using RumbleStreamCompanion.Core.Interfaces;
using RumbleStreamCompanion.Core.Models.Chat;
using RumbleStreamCompanion.Core.Models.Events;

namespace RumbleStreamCompanion.Services.Tests.TestDoubles;

/// <summary>Recording fake <see cref="IChatGameManager"/> for the command/engine suites.</summary>
public sealed class FakeChatGameManager : IChatGameManager
{
    public int HandleChatCalls;
    public int OnStreamEndedCalls;
    public ConcurrentQueue<(string User, int Option)> Predictions { get; } = new();
    public ConcurrentQueue<int> Resolves { get; } = new();
    public ConcurrentQueue<(GameType Type, string Initiator, string? Args)> Starts { get; } = new();
    public ConcurrentQueue<string> Ends { get; } = new();

    public GameStateSnapshot StateToReturn { get; set; } =
        new() { GameType = GameType.None, Phase = GamePhase.Idle };

    public GameStateSnapshot CurrentState => StateToReturn;

    public Task<bool> StartGameAsync(GameType gameType, string initiator, string? args, CancellationToken cancellationToken)
    {
        Starts.Enqueue((gameType, initiator, args));
        return Task.FromResult(true);
    }

    public Task EndCurrentGameAsync(string reason, CancellationToken cancellationToken)
    {
        Ends.Enqueue(reason);
        return Task.CompletedTask;
    }

    public Task HandleChatAsync(ChatMessageReceived message, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref HandleChatCalls);
        return Task.CompletedTask;
    }

    public Task SubmitPredictionAsync(string username, int optionNumber, CancellationToken cancellationToken)
    {
        Predictions.Enqueue((username, optionNumber));
        return Task.CompletedTask;
    }

    public Task<bool> ResolvePredictionAsync(int winningOption, CancellationToken cancellationToken)
    {
        Resolves.Enqueue(winningOption);
        return Task.FromResult(true);
    }

    public Task OnStreamEndedAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref OnStreamEndedCalls);
        return Task.CompletedTask;
    }
}
