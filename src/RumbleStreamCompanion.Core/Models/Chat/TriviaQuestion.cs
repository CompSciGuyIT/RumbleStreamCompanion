namespace RumbleStreamCompanion.Core.Models.Chat;

/// <summary>
/// A trivia question loaded from content (or the embedded fallback set). Answer matching
/// is exact but case-insensitive, so common alternate spellings belong in
/// <see cref="AcceptableAnswers"/>.
/// </summary>
public sealed record TriviaQuestion
{
    public required string Question { get; init; }
    public required string Answer { get; init; }
    public IReadOnlyList<string> AcceptableAnswers { get; init; } = [];
    public string? Category { get; init; }

    /// <summary>"easy" | "medium" | "hard" — informational only in V1.</summary>
    public string? Difficulty { get; init; }
}
