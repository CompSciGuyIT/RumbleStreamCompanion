using System.Collections.Concurrent;
using RumbleStreamCompanion.Core.Interfaces;
using RumbleStreamCompanion.Core.Models.Alerts;
using RumbleStreamCompanion.Core.Models.Chat;
using RumbleStreamCompanion.Core.Models.Diagnostics;
using RumbleStreamCompanion.Core.Models.Events;

namespace RumbleStreamCompanion.Services.Tests.TestDoubles;

/// <summary>
/// Hand-rolled recording fake for <see cref="IOverlayHost"/>. Every broadcast call is
/// appended to a public thread-safe list so tests can assert what the pipeline pushed,
/// including from background-service loops. Shared across the chat/games/pipeline suites.
/// </summary>
public sealed class FakeOverlayHost : IOverlayHost
{
    public ConcurrentQueue<StreamEvent> Events { get; } = new();
    public ConcurrentQueue<AlertAction> Alerts { get; } = new();
    public ConcurrentQueue<DiagnosticToast> Toasts { get; } = new();
    public ConcurrentQueue<(string Type, object Payload)> RawMessages { get; } = new();
    public ConcurrentQueue<CommandResponse> CommandResponses { get; } = new();
    public ConcurrentQueue<GameStateSnapshot> GameStates { get; } = new();
    public ConcurrentQueue<PollSnapshot> PollStates { get; } = new();
    public ConcurrentQueue<int> HypeCounts { get; } = new();

    public Task BroadcastAsync(StreamEvent streamEvent, CancellationToken cancellationToken)
    {
        Events.Enqueue(streamEvent);
        return Task.CompletedTask;
    }

    public Task BroadcastAlertAsync(AlertAction action, CancellationToken cancellationToken)
    {
        Alerts.Enqueue(action);
        return Task.CompletedTask;
    }

    public Task BroadcastToastAsync(DiagnosticToast toast, CancellationToken cancellationToken)
    {
        Toasts.Enqueue(toast);
        return Task.CompletedTask;
    }

    public Task BroadcastRawAsync(string type, object payload, CancellationToken cancellationToken)
    {
        RawMessages.Enqueue((type, payload));
        return Task.CompletedTask;
    }

    public Task BroadcastCommandResponseAsync(CommandResponse response, CancellationToken cancellationToken)
    {
        CommandResponses.Enqueue(response);
        return Task.CompletedTask;
    }

    public Task BroadcastGameStateAsync(GameStateSnapshot state, CancellationToken cancellationToken)
    {
        GameStates.Enqueue(state);
        return Task.CompletedTask;
    }

    public Task BroadcastPollStateAsync(PollSnapshot poll, CancellationToken cancellationToken)
    {
        PollStates.Enqueue(poll);
        return Task.CompletedTask;
    }

    public Task BroadcastHypeAsync(int hypeCount, CancellationToken cancellationToken)
    {
        HypeCounts.Enqueue(hypeCount);
        return Task.CompletedTask;
    }
}
