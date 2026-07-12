using RumbleStreamCompanion.Core.Interfaces;
using RumbleStreamCompanion.Core.Models.Events;

namespace RumbleStreamCompanion.Services.Chat.Commands;

/// <summary>
/// <c>!predict &lt;number&gt;</c> — casts a silent prediction vote for the active prediction
/// game. Always returns null (voting is silent, same rationale as poll votes).
/// </summary>
public sealed class PredictCommand : IChatCommand
{
    private readonly IChatGameManager _gameManager;

    public PredictCommand(IChatGameManager gameManager) => _gameManager = gameManager;

    public string Name => "predict";
    public string Description => "Vote on the active prediction (!predict <number>).";
    public bool ModOnly => false;

    public async Task<string?> ExecuteAsync(ChatMessageReceived message, string args, CancellationToken cancellationToken)
    {
        if (int.TryParse(args.Trim(), out var optionNumber))
        {
            await _gameManager.SubmitPredictionAsync(message.Username, optionNumber, cancellationToken);
        }

        return null;
    }
}
