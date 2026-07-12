using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;

namespace RumbleStreamCompanion.Services.UserSettings;

/// <summary>
/// Produces a portable export payload from the current merged user settings,
/// with all secret fields stripped entirely (keys removed, not nulled).
/// The payload is wrapped in a metadata envelope suitable for JSON file export.
/// </summary>
public interface ISettingsExportService
{
    /// <summary>
    /// Builds the export envelope. Secret fields are removed from the sections
    /// object; the caller should serialise the returned <see cref="JsonObject"/>
    /// to JSON and offer it as a file download.
    /// </summary>
    Task<JsonObject> BuildExportAsync(CancellationToken ct = default);
}

/// <summary>
/// Implementation of <see cref="ISettingsExportService"/>.
///
/// Export envelope shape:
/// <list type="bullet">
///   <item><description><c>schemaVersion</c> — always 1</description></item>
///   <item><description><c>exportedAt</c> — ISO-8601 UTC timestamp (round-trip format)</description></item>
///   <item><description><c>app</c> — always "RumbleStreamCompanion"</description></item>
///   <item><description><c>appVersion</c> — executing assembly version, or "0.0.0"</description></item>
///   <item><description><c>sections</c> — merged settings with all secret keys removed</description></item>
/// </list>
/// </summary>
public sealed class SettingsExportService : ISettingsExportService
{
    private readonly IUserSettingsStore        _store;
    private readonly IDefaultSettingsProvider  _defaults;
    private readonly ILogger<SettingsExportService> _logger;

    public SettingsExportService(
        IUserSettingsStore        store,
        IDefaultSettingsProvider  defaults,
        ILogger<SettingsExportService> logger)
    {
        _store    = store;
        _defaults = defaults;
        _logger   = logger;
    }

    /// <inheritdoc />
    public async Task<JsonObject> BuildExportAsync(CancellationToken ct = default)
    {
        // Load and merge exactly as the GET /api/settings endpoint does.
        var user   = await _store.LoadAsync(ct).ConfigureAwait(false);
        var merged = _store.MergeWithDefaults(_defaults.GetDefaults(), user);

        // Strip secret fields — keys are deleted, not set to null.
        StripSecrets(merged);

        _logger.LogDebug("Export payload built; {SectionCount} sections", merged.Count);

        var appVersion = Assembly.GetExecutingAssembly()
                             .GetName()
                             .Version
                             ?.ToString()
                         ?? "0.0.0";

        var envelope = new JsonObject(JsonNodeDefaults.CaseInsensitive)
        {
            ["schemaVersion"] = 1,
            ["exportedAt"]    = DateTimeOffset.UtcNow.ToString("o"),
            ["app"]           = "RumbleStreamCompanion",
            ["appVersion"]    = appVersion,
            ["sections"]      = merged,
        };

        return envelope;
    }

    // ── Helpers ──────────────────────────────────────────────────────

    /// <summary>
    /// Walks <see cref="SettingsSecrets.MaskedPaths"/> and removes each key from
    /// <paramref name="root"/> so that secret values are not present in the export.
    /// If a secret field does not exist in the merged settings it is silently ignored.
    /// </summary>
    private static void StripSecrets(JsonObject root)
    {
        foreach (var path in SettingsSecrets.MaskedPaths)
        {
            var parts = path.Split('.');
            JsonNode? node = root;

            // Walk to the parent object of the leaf key.
            for (int i = 0; i < parts.Length - 1 && node is JsonObject obj; i++)
            {
                node = obj[parts[i]];
            }

            if (node is JsonObject parent)
            {
                parent.Remove(parts[^1]);
            }
        }
    }
}
