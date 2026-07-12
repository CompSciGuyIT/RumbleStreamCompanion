using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Core.Models.Chat;

namespace RumbleStreamCompanion.Services.Chat.Games;

/// <summary>Supplies questions for the Trivia game.</summary>
public interface ITriviaQuestionProvider
{
    TriviaQuestion GetRandomQuestion();
    int QuestionCount { get; }
}

/// <summary>
/// Loads trivia questions lazily from <see cref="ChatGameOptions.TriviaQuestionsPath"/>
/// (relative paths resolve against <see cref="AppContext.BaseDirectory"/>), caches them, and
/// fails soft: a missing/malformed file logs one warning and falls back to a small embedded
/// set so games always work out of the box.
/// </summary>
public sealed class TriviaQuestionProvider : ITriviaQuestionProvider
{
    private static readonly TriviaQuestion[] EmbeddedQuestions =
    [
        new() { Question = "What year was Rumble founded?", Answer = "2013", Category = "Rumble", Difficulty = "medium" },
        new() { Question = "How many sides does a hexagon have?", Answer = "6", AcceptableAnswers = ["six"], Category = "Math", Difficulty = "easy" },
        new() { Question = "What planet is known as the Red Planet?", Answer = "Mars", Category = "Science", Difficulty = "easy" },
        new() { Question = "What does CPU stand for? (one word: the middle word)", Answer = "Processing", Category = "Tech", Difficulty = "medium" },
        new() { Question = "In gaming, what does FPS most commonly stand for? (one word: the last word)", Answer = "Shooter", AcceptableAnswers = ["second"], Category = "Gaming", Difficulty = "hard" }
    ];

    private readonly IOptions<ChatGameOptions> _options;
    private readonly ILogger<TriviaQuestionProvider> _logger;
    private readonly Lock _lock = new();
    private TriviaQuestion[]? _questions;

    public TriviaQuestionProvider(IOptions<ChatGameOptions> options, ILogger<TriviaQuestionProvider> logger)
    {
        _options = options;
        _logger = logger;
    }

    /// <summary>Test seam: construct with an explicit question list (skips file loading).</summary>
    internal TriviaQuestionProvider(IEnumerable<TriviaQuestion> questions)
    {
        _options = null!;
        _logger = null!;
        _questions = questions.ToArray();
    }

    public int QuestionCount => EnsureLoaded().Length;

    public TriviaQuestion GetRandomQuestion()
    {
        var questions = EnsureLoaded();
        return questions[Random.Shared.Next(questions.Length)];
    }

    private TriviaQuestion[] EnsureLoaded()
    {
        if (_questions is not null)
            return _questions;

        lock (_lock)
        {
            _questions ??= LoadOrFallback();
            return _questions;
        }
    }

    private TriviaQuestion[] LoadOrFallback()
    {
        var path = ResolvePath(_options.Value.TriviaQuestionsPath);
        try
        {
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                var doc = JsonSerializer.Deserialize<QuestionFile>(json, JsonOpts);
                var valid = (doc?.Questions ?? [])
                    .Where(q => !string.IsNullOrWhiteSpace(q.Question) && !string.IsNullOrWhiteSpace(q.Answer))
                    .ToArray();

                var skipped = (doc?.Questions?.Count ?? 0) - valid.Length;
                if (skipped > 0)
                    _logger?.LogWarning("TriviaQuestionProvider skipped {Count} entries with blank question/answer", skipped);

                if (valid.Length >= 1)
                    return valid;

                _logger?.LogWarning("Trivia file {Path} had no valid entries — using embedded set", path);
            }
            else
            {
                _logger?.LogWarning("Trivia questions file not found at {Path} — using embedded set", path);
            }
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to load trivia questions from {Path} — using embedded set", path);
        }

        return EmbeddedQuestions;
    }

    private static string ResolvePath(string path)
        => Path.IsPathRooted(path) ? path : Path.Combine(AppContext.BaseDirectory, path);

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private sealed record QuestionFile
    {
        [JsonPropertyName("questions")]
        public List<TriviaQuestion>? Questions { get; init; }
    }
}
