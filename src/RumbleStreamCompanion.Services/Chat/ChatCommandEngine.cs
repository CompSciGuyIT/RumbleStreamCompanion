using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Core.Interfaces;
using RumbleStreamCompanion.Core.Models.Chat;
using RumbleStreamCompanion.Core.Models.Events;
using RumbleStreamCompanion.Services.EventBus;

namespace RumbleStreamCompanion.Services.Chat;

/// <summary>
/// Consumes the broadcaster's <see cref="StreamEvent"/> fan-out and dispatches chat commands
/// (and forwards chat to the games). Like the other consumers (A.1) it subscribes in its
/// constructor so it attaches before the broadcaster drains. The Rumble API is read-only, so
/// responses are pushed to overlays/dashboard, never posted back to Rumble chat.
/// </summary>
public sealed class ChatCommandEngine : BackgroundService
{
    private readonly ChannelReader<StreamEvent> _reader;
    private readonly IReadOnlyDictionary<string, IChatCommand> _commands;
    private readonly IChatGameManager _gameManager;
    private readonly IOverlayHost _overlayHost;
    private readonly IOptionsMonitor<ChatCommandOptions> _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ChatCommandEngine> _logger;

    // Cooldown state.
    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastGlobalFire = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<(string Command, string User), DateTimeOffset> _lastUserFire = new();

    public ChatCommandEngine(
        EventBroadcaster broadcaster,
        IEnumerable<IChatCommand> commands,
        IChatGameManager gameManager,
        IOverlayHost overlayHost,
        IOptionsMonitor<ChatCommandOptions> options,
        TimeProvider timeProvider,
        ILogger<ChatCommandEngine> logger)
    {
        _reader = broadcaster.Subscribe(); // constructor-time subscription (A.1 ordering rule)
        _gameManager = gameManager;
        _overlayHost = overlayHost;
        _options = options;
        _timeProvider = timeProvider;
        _logger = logger;

        var map = new Dictionary<string, IChatCommand>(StringComparer.OrdinalIgnoreCase);
        foreach (var command in commands)
        {
            if (!map.TryAdd(command.Name, command))
                throw new InvalidOperationException($"Duplicate chat command name: '{command.Name}'.");
        }
        _commands = map;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("ChatCommandEngine started with {Count} commands", _commands.Count);

        try
        {
            await foreach (var streamEvent in _reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await HandleEventAsync(streamEvent, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    // One bad event/command must not kill the engine loop.
                    _logger.LogError(ex, "ChatCommandEngine failed handling {EventType}",
                        streamEvent.GetType().Name);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        finally
        {
            _logger.LogInformation("ChatCommandEngine stopped");
        }
    }

    /// <summary>
    /// Handles a single event: stream-end reset, chat-to-games forwarding, and command
    /// dispatch. Exposed <see langword="internal"/> so tests can drive it directly.
    /// </summary>
    internal async Task HandleEventAsync(StreamEvent streamEvent, CancellationToken cancellationToken)
    {
        if (streamEvent is StreamEnded)
        {
            await _gameManager.OnStreamEndedAsync(cancellationToken);
            return;
        }

        if (streamEvent is not ChatMessageReceived msg)
            return;

        // Games consume plain-text answers, so forward every chat message first — even when
        // commands are disabled.
        await _gameManager.HandleChatAsync(msg, cancellationToken);

        var opts = _options.CurrentValue;
        if (!opts.Enabled)
            return;

        var prefix = string.IsNullOrEmpty(opts.Prefix) ? "!" : opts.Prefix;
        if (string.IsNullOrEmpty(msg.Text) || !msg.Text.StartsWith(prefix, StringComparison.Ordinal))
            return;

        // Parse: strip prefix, split on first whitespace.
        var body = msg.Text[prefix.Length..].TrimStart();
        if (body.Length == 0)
            return;

        var space = body.IndexOf(' ');
        var commandName = (space < 0 ? body : body[..space]).ToLowerInvariant();
        var args = space < 0 ? string.Empty : body[(space + 1)..].Trim();

        if (!_commands.TryGetValue(commandName, out var command))
        {
            // Chat is full of "!" noise — never respond to unknown commands.
            _logger.LogDebug("Unknown chat command: {Command}", commandName);
            return;
        }

        if (opts.DisabledCommands.Contains(commandName, StringComparer.OrdinalIgnoreCase))
        {
            _logger.LogDebug("Chat command disabled: {Command}", commandName);
            return;
        }

        // Mod gate for ModOnly commands.
        if (command.ModOnly && !HasModeratorBadge(msg, opts))
        {
            _logger.LogDebug("Non-mod attempted mod-only command: {Command}", commandName);
            return;
        }

        var now = _timeProvider.GetUtcNow();

        // Global per-command cooldown.
        if (_lastGlobalFire.TryGetValue(commandName, out var lastGlobal)
            && (now - lastGlobal).TotalMilliseconds < opts.GlobalCooldownMs)
        {
            _logger.LogDebug("Command {Command} on global cooldown", commandName);
            return;
        }

        // Per-user per-command cooldown.
        var userKey = (commandName, msg.Username);
        if (_lastUserFire.TryGetValue(userKey, out var lastUser)
            && (now - lastUser).TotalMilliseconds < opts.PerUserCooldownMs)
        {
            _logger.LogDebug("Command {Command} on per-user cooldown for {User}", commandName, msg.Username);
            return;
        }

        string? responseText;
        try
        {
            responseText = await command.ExecuteAsync(msg, args, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Chat command {Command} threw", commandName);
            return;
        }

        // Only a real response arms the cooldowns (a null response, e.g. !poll with no active
        // poll, must not lock the command).
        if (string.IsNullOrEmpty(responseText))
            return;

        _lastGlobalFire[commandName] = now;
        _lastUserFire[userKey] = now;
        PruneUserCooldowns(now);

        await _overlayHost.BroadcastCommandResponseAsync(new CommandResponse
        {
            Command = commandName,
            RequestedBy = msg.Username,
            Text = responseText,
            OccurredAt = now
        }, cancellationToken);
    }

    private static bool HasModeratorBadge(ChatMessageReceived msg, ChatCommandOptions opts)
        => msg.Badges.Any(b => opts.ModeratorBadges.Contains(b, StringComparer.OrdinalIgnoreCase));

    /// <summary>Inline prune: when the per-user table grows large, drop entries older than 10 minutes.</summary>
    private void PruneUserCooldowns(DateTimeOffset now)
    {
        if (_lastUserFire.Count <= 2000)
            return;

        var cutoff = now - TimeSpan.FromMinutes(10);
        foreach (var (key, when) in _lastUserFire)
        {
            if (when < cutoff)
                _lastUserFire.TryRemove(key, out _);
        }
    }
}
