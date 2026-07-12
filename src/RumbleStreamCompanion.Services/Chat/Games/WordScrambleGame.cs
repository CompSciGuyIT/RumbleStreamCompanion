using RumbleStreamCompanion.Core.Models.Chat;
using RumbleStreamCompanion.Core.Models.Events;

namespace RumbleStreamCompanion.Services.Chat.Games;

/// <summary>
/// Word Scramble: viewers unscramble a shuffled word by typing the answer in chat. Winner is
/// the first exact (case-insensitive, trimmed) match.
/// </summary>
internal sealed class WordScrambleGame : IChatGame
{
    internal string Word { get; }
    internal string Scrambled { get; }

    public WordScrambleGame(IScrambleWordProvider wordProvider)
    {
        Word = wordProvider.GetRandomWord().Trim();
        Scrambled = Scramble(Word);
    }

    public GameType Type => GameType.WordScramble;
    public string Prompt => $"Unscramble: {Scrambled.ToUpperInvariant()}";
    public string AnswerReveal => $"The word was {Word.ToUpperInvariant()}";
    public IReadOnlyList<string> Options => [];
    public IReadOnlyList<int> Tallies => [];

    public GameChatResult HandleChat(ChatMessageReceived message)
    {
        return string.Equals(message.Text.Trim(), Word, StringComparison.OrdinalIgnoreCase)
            ? new GameChatResult(true, message.Username)
            : default;
    }

    /// <summary>
    /// Fisher-Yates shuffle of the letters, re-shuffling up to 10 times if the result equals
    /// the original (then accept — e.g. "aaa" can never differ).
    /// </summary>
    private static string Scramble(string word)
    {
        if (word.Length <= 1)
            return word;

        var chars = word.ToCharArray();
        for (var attempt = 0; attempt < 10; attempt++)
        {
            for (var i = chars.Length - 1; i > 0; i--)
            {
                var j = Random.Shared.Next(i + 1);
                (chars[i], chars[j]) = (chars[j], chars[i]);
            }

            if (!new string(chars).Equals(word, StringComparison.Ordinal))
                break;
        }

        return new string(chars);
    }
}
