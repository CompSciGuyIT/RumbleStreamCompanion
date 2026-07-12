using System.Text;
using RumbleStreamCompanion.Core.Interfaces;
using RumbleStreamCompanion.Core.Models.Events;

namespace RumbleStreamCompanion.Services.Chat.Commands;

/// <summary>
/// <c>!poll</c> — with no args, shows the current standings; with a number, casts a vote.
/// Votes are silent (a busy chat would flood the overlay), so a vote returns no response.
/// </summary>
public sealed class PollCommand : IChatCommand
{
    private readonly PollService _pollService;

    public PollCommand(PollService pollService) => _pollService = pollService;

    public string Name => "poll";
    public string Description => "Show the active poll (!poll) or vote (!poll <number>).";
    public bool ModOnly => false;

    public async Task<string?> ExecuteAsync(ChatMessageReceived message, string args, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(args))
        {
            var snapshot = _pollService.GetSnapshot();
            if (snapshot is null)
                return null;

            var sb = new StringBuilder($"POLL: {snapshot.Question} —");
            for (var i = 0; i < snapshot.Options.Count; i++)
            {
                var count = i < snapshot.Tallies.Count ? snapshot.Tallies[i] : 0;
                sb.Append($" {i + 1}) {snapshot.Options[i]} ({count})");
            }
            return sb.ToString();
        }

        if (int.TryParse(args.Trim(), out var optionNumber))
        {
            // Silent vote — success or invalid option both return null.
            await _pollService.VoteAsync(message.Username, optionNumber, cancellationToken);
        }

        return null;
    }
}
