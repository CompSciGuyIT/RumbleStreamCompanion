using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;

namespace RumbleStreamCompanion.Services.UserSettings;

// ── Models ───────────────────────────────────────────────────────────────────

/// <summary>
/// Read-only view of a parsed export file, returned by
/// <see cref="ISettingsImportService.Preview"/> before the user commits.
/// </summary>
public sealed record ImportPreview(
    int                      SchemaVersion,
    string?                  ExportedAt,
    string?                  App,
    string?                  AppVersion,
    /// <summary>Sections present in the payload AND recognised by the application.</summary>
    IReadOnlyList<string>    KnownSections,
    /// <summary>Sections present in the payload but not in <see cref="SettingsImportService.KnownSectionNames"/>.</summary>
    IReadOnlyList<string>    UnknownSections,
    /// <summary>Non-fatal issues: version mismatches, malformed sub-fields, etc.</summary>
    IReadOnlyList<string>    Warnings,
    /// <summary>The raw <c>sections</c> object from the file (null if parsing failed).</summary>
    JsonObject?              Payload
);

/// <summary>
/// Request body for the apply step — the user selects which sections to write.
/// </summary>
public sealed record ImportApplyRequest(
    /// <summary>
    /// The full export envelope (schemaVersion, sections, …) or a bare sections object.
    /// Both forms are accepted.
    /// </summary>
    JsonObject               Payload,
    /// <summary>Section names the user has checked in the import preview UI.</summary>
    IReadOnlyList<string>    Sections
);

/// <summary>
/// Result returned after the apply step is complete.
/// </summary>
public sealed record ImportApplyResult(
    IReadOnlyList<string>    Applied,
    /// <summary>Sections the user did not select.</summary>
    IReadOnlyList<string>    Skipped,
    /// <summary>Section names in the payload that are not known to the application.</summary>
    IReadOnlyList<string>    Unknown,
    IReadOnlyList<string>    Warnings,
    bool                     Success
);

// ── Interface ─────────────────────────────────────────────────────────────────

/// <summary>
/// Parses and applies settings import files produced by <see cref="ISettingsExportService"/>.
/// </summary>
public interface ISettingsImportService
{
    /// <summary>
    /// Synchronous parse pass — returns a preview without touching the store.
    /// Accepts a full export envelope or a bare sections-style object.
    /// </summary>
    ImportPreview Preview(JsonObject? payload);

    /// <summary>
    /// Writes the selected sections to the user settings store, preserving existing
    /// secret fields if the import file omitted them.
    /// </summary>
    Task<ImportApplyResult> ApplyAsync(
        JsonObject?           payload,
        IReadOnlyList<string> selectedSections,
        CancellationToken     ct = default);
}

// ── Implementation ────────────────────────────────────────────────────────────

/// <summary>
/// Implementation of <see cref="ISettingsImportService"/>.
///
/// <para>
/// Lenient import policy: only sections recognised by the application are written;
/// unknown sections are listed in <see cref="ImportApplyResult.Unknown"/> and ignored.
/// Malformed fields within known sections produce warnings rather than failures.
/// </para>
/// <para>
/// Secret preservation: if the import file omits a secret field (e.g. <c>RumbleApi.ApiKey</c>)
/// the existing value from the merged store is injected into the patch before saving,
/// so the user's credentials are never accidentally cleared by an import.
/// </para>
/// </summary>
public sealed class SettingsImportService : ISettingsImportService
{
    /// <summary>All section names the application understands.</summary>
    public static readonly IReadOnlyList<string> KnownSectionNames =
    [
        "RumbleApi",
        "Polling",
        "Obs",
        "Watchdog",
        "AlertRules",
        "Session",
        "Overlay",
        "SchemaMonitor",
        "Report",
        "ChatCommands",
        "ChatGames",
    ];

    private const int SupportedSchemaVersion = 1;

    private readonly IUserSettingsStore       _store;
    private readonly IDefaultSettingsProvider _defaults;
    private readonly ILogger<SettingsImportService> _logger;

    public SettingsImportService(
        IUserSettingsStore       store,
        IDefaultSettingsProvider defaults,
        ILogger<SettingsImportService> logger)
    {
        _store    = store;
        _defaults = defaults;
        _logger   = logger;
    }

    // ── Preview ──────────────────────────────────────────────────────

    /// <inheritdoc />
    public ImportPreview Preview(JsonObject? payload)
    {
        if (payload is null)
        {
            return new ImportPreview(
                SchemaVersion:   0,
                ExportedAt:      null,
                App:             null,
                AppVersion:      null,
                KnownSections:   [],
                UnknownSections: [],
                Warnings:        ["Payload is null or could not be parsed."],
                Payload:         null);
        }

        var warnings = new List<string>();

        // Detect envelope vs. bare-sections format.
        // An envelope has a top-level "sections" property that is a JsonObject.
        JsonObject? sectionsObj;
        int  schemaVersion = 0;
        string? exportedAt = null, app = null, appVersion = null;

        var sectionsNode = payload["sections"];
        if (sectionsNode is JsonObject envSections)
        {
            // Full envelope format.
            sectionsObj = envSections;

            // Read metadata fields; tolerate missing/wrong-type gracefully.
            try { schemaVersion = payload["schemaVersion"]?.GetValue<int>() ?? 0; }
            catch { warnings.Add("Could not read schemaVersion."); }

            try { exportedAt  = payload["exportedAt"]?.GetValue<string>();  } catch { /* ignore */ }
            try { app         = payload["app"]?.GetValue<string>();         } catch { /* ignore */ }
            try { appVersion  = payload["appVersion"]?.GetValue<string>();  } catch { /* ignore */ }

            if (schemaVersion != SupportedSchemaVersion)
            {
                warnings.Add(
                    $"Schema version mismatch: file is v{schemaVersion}, app supports v{SupportedSchemaVersion}. " +
                    "Importing what we can recognise.");
            }
        }
        else
        {
            // Bare-sections format — treat the whole payload as the sections object.
            sectionsObj  = payload;
            schemaVersion = SupportedSchemaVersion; // assume current
            warnings.Add("No envelope detected; treating entire payload as sections object.");
        }

        // Classify sections.
        var known   = new List<string>();
        var unknown = new List<string>();

        foreach (var key in sectionsObj.Select(kv => kv.Key))
        {
            if (KnownSectionNames.Contains(key, StringComparer.OrdinalIgnoreCase))
                known.Add(key);
            else
                unknown.Add(key);
        }

        if (unknown.Count > 0)
        {
            warnings.Add($"Unknown section(s) will be ignored: {string.Join(", ", unknown)}.");
        }

        return new ImportPreview(
            SchemaVersion:   schemaVersion,
            ExportedAt:      exportedAt,
            App:             app,
            AppVersion:      appVersion,
            KnownSections:   known,
            UnknownSections: unknown,
            Warnings:        warnings,
            Payload:         sectionsObj);
    }

    // ── Apply ────────────────────────────────────────────────────────

    /// <inheritdoc />
    public async Task<ImportApplyResult> ApplyAsync(
        JsonObject?           payload,
        IReadOnlyList<string> selectedSections,
        CancellationToken     ct = default)
    {
        if (payload is null)
        {
            return new ImportApplyResult(
                Applied:  [],
                Skipped:  [],
                Unknown:  [],
                Warnings: ["Payload is null — nothing applied."],
                Success:  false);
        }

        ImportPreview preview;
        try
        {
            preview = Preview(payload);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Preview failed during apply");
            return new ImportApplyResult(
                Applied:  [],
                Skipped:  [],
                Unknown:  [],
                Warnings: [$"Failed to parse payload: {ex.Message}"],
                Success:  false);
        }

        if (preview.Payload is null)
        {
            return new ImportApplyResult(
                Applied:  [],
                Skipped:  [],
                Unknown:  preview.UnknownSections,
                Warnings: preview.Warnings,
                Success:  false);
        }

        // Load current merged settings so we can re-inject secrets.
        JsonObject currentMerged;
        try
        {
            var user = await _store.LoadAsync(ct).ConfigureAwait(false);
            currentMerged = _store.MergeWithDefaults(_defaults.GetDefaults(), user);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load current settings during import apply");
            currentMerged = new JsonObject(JsonNodeDefaults.CaseInsensitive);
        }

        // Sections to actually write = user selection ∩ known ∩ payload keys.
        var toApply = selectedSections
            .Where(s => KnownSectionNames.Contains(s, StringComparer.OrdinalIgnoreCase))
            .Where(s => preview.Payload.ContainsKey(s))
            .ToList();

        var skipped = preview.KnownSections
            .Where(s => !toApply.Contains(s, StringComparer.OrdinalIgnoreCase))
            .ToList();

        var warnings = new List<string>(preview.Warnings);
        var applied  = new List<string>();
        var patch    = new JsonObject(JsonNodeDefaults.CaseInsensitive);

        foreach (var section in toApply)
        {
            // Deep-clone the section so we don't mutate the preview payload.
            JsonObject? sectionNode;
            try
            {
                sectionNode = preview.Payload[section]?.DeepClone() as JsonObject;
            }
            catch (Exception ex)
            {
                warnings.Add($"Could not clone section '{section}': {ex.Message}. Skipping.");
                skipped.Add(section);
                continue;
            }

            if (sectionNode is null)
            {
                warnings.Add($"Section '{section}' is not a JSON object in the payload. Skipping.");
                skipped.Add(section);
                continue;
            }

            // Re-inject secrets from current merged settings if the import file omitted them.
            InjectMissingSecrets(section, sectionNode, currentMerged);

            patch[section] = sectionNode;
            applied.Add(section);
        }

        if (applied.Count == 0)
        {
            return new ImportApplyResult(
                Applied:  applied,
                Skipped:  skipped,
                Unknown:  preview.UnknownSections,
                Warnings: warnings,
                Success:  false);
        }

        try
        {
            await _store.SaveAsync(patch, ct).ConfigureAwait(false);
            _logger.LogInformation(
                "Import applied {Count} section(s): {Sections}",
                applied.Count,
                string.Join(", ", applied));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save imported settings");
            return new ImportApplyResult(
                Applied:  [],
                Skipped:  skipped,
                Unknown:  preview.UnknownSections,
                Warnings: [..warnings, $"Save failed: {ex.Message}"],
                Success:  false);
        }

        return new ImportApplyResult(
            Applied:  applied,
            Skipped:  skipped,
            Unknown:  preview.UnknownSections,
            Warnings: warnings,
            Success:  true);
    }

    // ── Helpers ──────────────────────────────────────────────────────

    /// <summary>
    /// For any secret path whose section matches <paramref name="sectionName"/>,
    /// if the field is absent in <paramref name="importedSection"/>, copy its
    /// current value from <paramref name="currentMerged"/> so it is preserved
    /// after the import is saved.
    /// </summary>
    private static void InjectMissingSecrets(
        string      sectionName,
        JsonObject  importedSection,
        JsonObject  currentMerged)
    {
        foreach (var path in SettingsSecrets.MaskedPaths)
        {
            var parts = path.Split('.');
            if (parts.Length < 2) continue;
            if (!string.Equals(parts[0], sectionName, StringComparison.OrdinalIgnoreCase)) continue;

            var fieldName = parts[1];

            // Only inject when the field is missing from the imported section.
            if (importedSection.ContainsKey(fieldName)) continue;

            // Read the current value from the merged store.
            var currentValue = currentMerged[parts[0]]?[fieldName];
            if (currentValue is not null)
            {
                importedSection[fieldName] = currentValue.DeepClone();
            }
        }
    }
}
