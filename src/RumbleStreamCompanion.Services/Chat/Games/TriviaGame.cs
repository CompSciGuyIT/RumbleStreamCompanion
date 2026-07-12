using RumbleStreamCompanion.Core.Models.Chat;
using RumbleStreamCompanion.Core.Models.Events;

namespace RumbleStreamCompanion.Services.Chat.Games;

/// <summary>
/// Trivia: viewers answer a question in chat. Winner is the first message matching the primary
/// answer or any acceptable alternate (case-insensitive, trimmed).
/// </summary>
internal sealed class TriviaGame : IChatGame
{
    internal TriviaQuestion Question { get; }

    public TriviaGame(ITriviaQuestionProvider provider)
    {
        Question = provider.GetRandomQuestion();
    }

    public GameType Type => GameType.Trivia;
    public string Prompt => Question.Question;
    public string AnswerReveal => $"Answer: {Question.Answer}";
    public IReadOnlyList<string> Options => [];
    public IReadOnlyList<int> Tallies => [];

    public GameChatResult HandleChat(ChatMessageReceived message)
    {
        var text = message.Text.Trim();
        var isMatch = string.Equals(text, Question.Answer, StringComparison.OrdinalIgnoreCase)
            || Question.AcceptableAnswers.Any(a => string.Equals(text, a, StringComparison.OrdinalIgnoreCase));

        return isMatch ? new GameChatResult(true, message.Username) : default;
    }
}
