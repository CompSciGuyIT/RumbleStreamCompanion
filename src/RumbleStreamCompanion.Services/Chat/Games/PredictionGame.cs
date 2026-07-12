using RumbleStreamCompanion.Core.Models.Chat;
using RumbleStreamCompanion.Core.Models.Events;

namespace RumbleStreamCompanion.Services.Chat.Games;

/// <summary>
/// Prediction: the streamer poses a question with 2-6 options; viewers vote with
/// <c>!predict N</c>. Unlike scramble/trivia it never wins via chat — the streamer resolves it
/// manually with <c>!game resolve N</c>, awarding points to everyone who picked the winner.
/// </summary>
internal sealed class PredictionGame : IChatGame
{
    private readonly Dictionary<string, int> _votes = new(StringComparer.OrdinalIgnoreCase); // user -> 0-based option

    public string Question { get; }
    public IReadOnlyList<string> OptionList { get; }

    private PredictionGame(string question, IReadOnlyList<string> options)
    {
        Question = question;
        OptionList = options;
    }

    /// <summary>
    /// Parses <c>"Question | opt1 | opt2 [| opt3 …]"</c>. Returns null when there are fewer
    /// than 2 or more than 6 options (the manager then broadcasts nothing).
    /// </summary>
    public static PredictionGame? Create(string? args)
    {
        if (string.IsNullOrWhiteSpace(args))
            return null;

        var segments = args.Split('|').Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();
        if (segments.Length < 3) // question + at least 2 options
            return null;

        var question = segments[0];
        var options = segments[1..];
        if (options.Length is < 2 or > 6)
            return null;

        return new PredictionGame(question, options);
    }

    public GameType Type => GameType.Prediction;
    public string Prompt => Question;
    public string AnswerReveal => string.Empty; // resolved manually
    public IReadOnlyList<string> Options => OptionList;
    public IReadOnlyList<int> Tallies => Tally();

    public GameChatResult HandleChat(ChatMessageReceived message) => default; // never wins via chat

    /// <summary>Records a 1-based vote; a re-vote replaces the user's previous choice.</summary>
    public void RecordVote(string username, int optionNumber)
    {
        if (string.IsNullOrWhiteSpace(username))
            return;
        if (optionNumber < 1 || optionNumber > OptionList.Count)
            return;
        _votes[username] = optionNumber - 1;
    }

    /// <summary>Returns the users who voted for <paramref name="winningOption"/> (1-based).</summary>
    public IReadOnlyList<string> Resolve(int winningOption)
    {
        var index = winningOption - 1;
        return _votes.Where(kv => kv.Value == index).Select(kv => kv.Key).ToArray();
    }

    private int[] Tally()
    {
        var tallies = new int[OptionList.Count];
        foreach (var optionIndex in _votes.Values)
        {
            if (optionIndex >= 0 && optionIndex < tallies.Length)
                tallies[optionIndex]++;
        }
        return tallies;
    }
}
