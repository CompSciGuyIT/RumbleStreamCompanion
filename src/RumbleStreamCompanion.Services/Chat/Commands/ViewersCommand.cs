using RumbleStreamCompanion.Core.Interfaces;
using RumbleStreamCompanion.Core.Models.Events;

namespace RumbleStreamCompanion.Services.Chat.Commands;

/// <summary><c>!viewers</c> — current and peak viewer counts.</summary>
public sealed class ViewersCommand : IChatCommand
{
    private readonly ISessionStore _sessionStore;

    public ViewersCommand(ISessionStore sessionStore) => _sessionStore = sessionStore;

    public string Name => "viewers";
    public string Description => "Show the current and peak viewer counts.";
    public bool ModOnly => false;

    public Task<string?> ExecuteAsync(ChatMessageReceived message, string args, CancellationToken cancellationToken)
    {
        if (!_sessionStore.HasActiveSession || _sessionStore.GetCurrentStats() is not { } stats)
            return Task.FromResult<string?>("Stream is offline.");

        return Task.FromResult<string?>(
            $"{stats.CurrentViewers} watching now (peak {stats.PeakViewers})");
    }
}
