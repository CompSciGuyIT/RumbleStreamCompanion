using RumbleStreamCompanion.Core.Interfaces;
using RumbleStreamCompanion.Core.Models.Events;

namespace RumbleStreamCompanion.Services.Chat.Commands;

/// <summary>
/// <c>!hype</c> — bumps the session hype counter and echoes the new level. Also broadcasts
/// <c>HypeChanged</c> so the game overlay's live hype counter updates.
/// </summary>
public sealed class HypeCommand : IChatCommand
{
    private readonly ISessionStore _sessionStore;
    private readonly IOverlayHost _overlayHost;

    public HypeCommand(ISessionStore sessionStore, IOverlayHost overlayHost)
    {
        _sessionStore = sessionStore;
        _overlayHost = overlayHost;
    }

    public string Name => "hype";
    public string Description => "Add to the stream hype meter.";
    public bool ModOnly => false;

    public async Task<string?> ExecuteAsync(ChatMessageReceived message, string args, CancellationToken cancellationToken)
    {
        // IncrementHype is a no-op returning 0 when no session is active.
        var count = _sessionStore.IncrementHype();
        await _overlayHost.BroadcastHypeAsync(count, cancellationToken);
        return $"🔥 Hype level: {count}!";
    }
}
