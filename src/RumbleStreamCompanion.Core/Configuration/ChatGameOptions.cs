namespace RumbleStreamCompanion.Core.Configuration;

/// <summary>Configuration for the chat-games subsystem (section <c>ChatGames</c>).</summary>
public sealed class ChatGameOptions
{
    public const string SectionName = "ChatGames";

    /// <summary>Gates <c>StartGameAsync</c> + <c>HandleChat</c> when false.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Scramble/trivia answer window, in seconds.</summary>
    public int RoundSeconds { get; set; } = 60;

    public int PointsPerWin { get; set; } = 10;

    public int MaxLeaderboardEntries { get; set; } = 10;

    public string TriviaQuestionsPath { get; set; } = "./content/trivia-questions.json";

    public string ScrambleWordsPath { get; set; } = "./content/scramble-words.json";
}
