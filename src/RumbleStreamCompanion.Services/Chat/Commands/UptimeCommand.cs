using RumbleStreamCompanion.Core.Interfaces;
using RumbleStreamCompanion.Core.Models.Events;

namespace RumbleStreamCompanion.Services.Chat.Commands;

/// <summary><c>!uptime</c> — how long the stream has been live.</summary>
public sealed class UptimeCommand : IChatCommand
{
    private readonly ISessionStore _sessionStore;

    public UptimeCommand(ISessionStore sessionStore) => _sessionStore = sessionStore;

    public string Name => "uptime";
    public string Description => "Show how long the stream has been live.";
    public bool ModOnly => false;

    public Task<string?> ExecuteAsync(ChatMessageReceived message, string args, CancellationToken cancellationToken)
    {
        if (!_sessionStore.HasActiveSession || _sessionStore.GetCurrentStats() is not { } stats)
            return Task.FromResult<string?>("Stream is offline.");

        return Task.FromResult<string?>($"Stream has been live for {FormatUptime(stats.Duration)}");
    }

    /// <summary>Formats a duration as "{d}d {h}h {m}m", omitting zero-leading units (min "0m").</summary>
    internal static string FormatUptime(TimeSpan duration)
    {
        if (duration < TimeSpan.Zero)
            duration = TimeSpan.Zero;

        var days = (int)duration.TotalDays;
        var hours = duration.Hours;
        var minutes = duration.Minutes;

        if (days > 0)
            return $"{days}d {hours}h {minutes}m";
        if (hours > 0)
            return $"{hours}h {minutes}m";
        return $"{minutes}m";
    }
}
