using RumbleStreamCompanion.Core.Models.Alerts;
using RumbleStreamCompanion.Core.Models.Chat;
using RumbleStreamCompanion.Core.Models.Diagnostics;
using RumbleStreamCompanion.Core.Models.Events;

namespace RumbleStreamCompanion.Core.Interfaces;

/// <summary>
/// Broadcasts normalized <see cref="StreamEvent"/> objects to connected overlay clients
/// (e.g. via WebSocket or Server-Sent Events).
/// </summary>
public interface IOverlayHost
{
    /// <summary>
    /// Broadcasts <paramref name="streamEvent"/> to all currently connected overlay clients.
    /// </summary>
    Task BroadcastAsync(StreamEvent streamEvent, CancellationToken cancellationToken);

    /// <summary>
    /// Broadcasts a fired <paramref name="action"/> to the alert overlay as an
    /// <c>AlertTriggered</c> message. The alert overlay uses the rule-configured
    /// priority and duration carried on the action (the single source of truth),
    /// instead of the client-side maps it used previously.
    /// </summary>
    Task BroadcastAlertAsync(AlertAction action, CancellationToken cancellationToken);

    /// <summary>
    /// Sends a <paramref name="toast"/> diagnostic notification to all connected dashboard clients.
    /// </summary>
    Task BroadcastToastAsync(DiagnosticToast toast, CancellationToken cancellationToken);

    /// <summary>
    /// Broadcasts an arbitrary <paramref name="type"/> + <paramref name="payload"/> pair
    /// using the standard WebSocket envelope. Used by the external overlay API.
    /// </summary>
    Task BroadcastRawAsync(string type, object payload, CancellationToken cancellationToken);

    /// <summary>Broadcasts a chat command's response as a <c>CommandResponse</c> message.</summary>
    Task BroadcastCommandResponseAsync(CommandResponse response, CancellationToken cancellationToken);

    /// <summary>Broadcasts the current game state as a <c>GameStateChanged</c> message.</summary>
    Task BroadcastGameStateAsync(GameStateSnapshot state, CancellationToken cancellationToken);

    /// <summary>Broadcasts the current poll state as a <c>PollStateChanged</c> message.</summary>
    Task BroadcastPollStateAsync(PollSnapshot poll, CancellationToken cancellationToken);

    /// <summary>Broadcasts the hype count as a <c>HypeChanged</c> message (<c>{ count }</c>).</summary>
    Task BroadcastHypeAsync(int hypeCount, CancellationToken cancellationToken);
}
