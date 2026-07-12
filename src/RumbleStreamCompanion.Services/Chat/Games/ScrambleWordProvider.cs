using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RumbleStreamCompanion.Core.Configuration;

namespace RumbleStreamCompanion.Services.Chat.Games;

/// <summary>Supplies words for the Word Scramble game.</summary>
public interface IScrambleWordProvider
{
    string GetRandomWord();
    int WordCount { get; }
}

/// <summary>
/// Loads scramble words lazily from <see cref="ChatGameOptions.ScrambleWordsPath"/> (relative
/// paths resolve against <see cref="AppContext.BaseDirectory"/>), caches them, and fails soft:
/// a missing/malformed file logs one warning and falls back to a small embedded set so games
/// always work out of the box.
/// </summary>
public sealed class ScrambleWordProvider : IScrambleWordProvider
{
    private static readonly string[] EmbeddedWords =
    [
        "stream", "overlay", "companion", "follower", "subscriber",
        "gaming", "keyboard", "monitor", "channel", "viewer",
        "trivia", "scramble", "hype", "raid", "emote"
    ];

    private readonly IOptions<ChatGameOptions> _options;
    private readonly ILogger<ScrambleWordProvider> _logger;
    private readonly Lock _lock = new();
    private string[]? _words;

    public ScrambleWordProvider(IOptions<ChatGameOptions> options, ILogger<ScrambleWordProvider> logger)
    {
        _options = options;
        _logger = logger;
    }

    /// <summary>Test seam: construct with an explicit word list (skips file loading).</summary>
    internal ScrambleWordProvider(IEnumerable<string> words)
    {
        _options = null!;
        _logger = null!;
        _words = words.ToArray();
    }

    public int WordCount => EnsureLoaded().Length;

    public string GetRandomWord()
    {
        var words = EnsureLoaded();
        return words[Random.Shared.Next(words.Length)];
    }

    private string[] EnsureLoaded()
    {
        if (_words is not null)
            return _words;

        lock (_lock)
        {
            _words ??= LoadOrFallback();
            return _words;
        }
    }

    private string[] LoadOrFallback()
    {
        var path = ResolvePath(_options.Value.ScrambleWordsPath);
        try
        {
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                var doc = JsonSerializer.Deserialize<WordFile>(json, JsonOpts);
                var valid = (doc?.Words ?? [])
                    .Where(w => !string.IsNullOrWhiteSpace(w))
                    .Select(w => w.Trim())
                    .ToArray();

                var skipped = (doc?.Words?.Count ?? 0) - valid.Length;
                if (skipped > 0)
                    _logger?.LogWarning("ScrambleWordProvider skipped {Count} blank word entries", skipped);

                if (valid.Length >= 1)
                    return valid;

                _logger?.LogWarning("Scramble words file {Path} had no valid entries — using embedded set", path);
            }
            else
            {
                _logger?.LogWarning("Scramble words file not found at {Path} — using embedded set", path);
            }
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to load scramble words from {Path} — using embedded set", path);
        }

        return EmbeddedWords;
    }

    private static string ResolvePath(string path)
        => Path.IsPathRooted(path) ? path : Path.Combine(AppContext.BaseDirectory, path);

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private sealed record WordFile
    {
        [JsonPropertyName("words")]
        public List<string>? Words { get; init; }
    }
}
