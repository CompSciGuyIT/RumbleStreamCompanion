using Microsoft.Extensions.Options;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Core.Interfaces;
using RumbleStreamCompanion.Core.Models.Chat;
using RumbleStreamCompanion.Core.Models.Events;

namespace RumbleStreamCompanion.Services.Chat.Commands;

/// <summary>
/// <c>!game</c> — status (anyone) plus mod-only subcommands to start/resolve/end games. The
/// class is not <see cref="IChatCommand.ModOnly"/>; it enforces mod access per-subcommand by
/// checking the caller's badges against <c>ChatCommands:ModeratorBadges</c>.
/// </summary>
public sealed class GameCommand : IChatCommand
{
    private readonly IChatGameManager _gameManager;
    private readonly IOptionsMonitor<ChatCommandOptions> _options;

    public GameCommand(IChatGameManager gameManager, IOptionsMonitor<ChatCommandOptions> options)
    {
        _gameManager = gameManager;
        _options = options;
    }

    public string Name => "game";
    public string Description => "Game status; mods: !game scramble | trivia | predict <q> | <a> | <b> | resolve <n> | end";
    public bool ModOnly => false;

    public async Task<string?> ExecuteAsync(ChatMessageReceived message, string args, CancellationToken cancellationToken)
    {
        args = args.Trim();

        // No args → status (anyone can see it).
        if (string.IsNullOrEmpty(args))
            return StatusText();

        var space = args.IndexOf(' ');
        var sub = (space < 0 ? args : args[..space]).ToLowerInvariant();
        var rest = space < 0 ? string.Empty : args[(space + 1)..].Trim();

        // Everything below is mod-only. Non-mods get silence (no spam-bait rejection).
        if (!IsModerator(message))
            return null;

        switch (sub)
        {
            case "scramble":
                await _gameManager.StartGameAsync(GameType.WordScramble, message.Username, null, cancellationToken);
                return null;

            case "trivia":
                await _gameManager.StartGameAsync(GameType.Trivia, message.Username, null, cancellationToken);
                return null;

            case "predict":
                await _gameManager.StartGameAsync(GameType.Prediction, message.Username, rest, cancellationToken);
                return null;

            case "resolve":
                if (int.TryParse(rest, out var winningOption))
                    await _gameManager.ResolvePredictionAsync(winningOption, cancellationToken);
                return null;

            case "end":
                await _gameManager.EndCurrentGameAsync($"ended by {message.Username}", cancellationToken);
                return null;

            default:
                return null;
        }
    }

    private string StatusText()
    {
        var state = _gameManager.CurrentState;
        if (state.GameType == GameType.None || state.Phase is GamePhase.Idle or GamePhase.Ended)
            return "No game running. Mods: !game scramble | trivia | predict <question> | <opt1> | <opt2>";

        var prompt = string.IsNullOrEmpty(state.Prompt) ? "" : $": {state.Prompt}";
        return $"{state.GameType} ({state.Phase}){prompt}";
    }

    private bool IsModerator(ChatMessageReceived message)
    {
        var badges = _options.CurrentValue.ModeratorBadges;
        return message.Badges.Any(b => badges.Contains(b, StringComparer.OrdinalIgnoreCase));
    }
}
