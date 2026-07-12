using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;

namespace RumbleStreamCompanion.Services.UserSettings;

internal static class JsonNodeDefaults
{
    public static readonly JsonNodeOptions CaseInsensitive = new() { PropertyNameCaseInsensitive = true };
}

/// <summary>
/// Loads and persists user-editable settings to %APPDATA%\RumbleStreamCompanion\user-settings.json.
/// Performs a field-by-field merge over the application defaults so that user files with
/// partial content still pick up new fields added in future releases.
/// </summary>
public interface IUserSettingsStore
{
    /// <summary>
    /// Absolute path to the user-settings.json file (in %APPDATA%\RumbleStreamCompanion).
    /// </summary>
    string FilePath { get; }

    /// <summary>
    /// Reads the current user-settings.json (or returns an empty object if missing).
    /// Values here override the defaults loaded from appsettings.json at startup.
    /// </summary>
    Task<JsonObject> LoadAsync(CancellationToken ct = default);

    /// <summary>
    /// Persists the provided settings object to disk, merging field-by-field with what is
    /// already stored so partial updates do not wipe out unrelated sections.
    /// </summary>
    Task SaveAsync(JsonObject patch, CancellationToken ct = default);

    /// <summary>
    /// Replaces the stored settings with the provided object (used by "reset to defaults").
    /// </summary>
    Task ReplaceAsync(JsonObject replacement, CancellationToken ct = default);

    /// <summary>
    /// Merges the provided defaults with the user settings and returns the resulting object.
    /// User values take precedence. Used by the settings service at startup.
    /// </summary>
    JsonObject MergeWithDefaults(JsonObject defaults, JsonObject userSettings);

    /// <summary>
    /// One-time silent migration: encrypts any plaintext secrets with DPAPI and
    /// persists the ciphertext back to user-settings.json (contracts §6).
    /// Idempotent — safe to call on every startup.
    /// </summary>
    Task MigrateSecretsAsync(CancellationToken ct = default);
}

public sealed class UserSettingsStore : IUserSettingsStore
{
    private readonly ILogger<UserSettingsStore> _logger;
    private readonly SemaphoreSlim _fileLock = new(1, 1);

    public string FilePath { get; }

    public UserSettingsStore(ILogger<UserSettingsStore> logger)
    {
        _logger = logger;

        var appData = Environment.GetEnvironmentVariable("APPDATA");
        if (string.IsNullOrWhiteSpace(appData))
        {
            appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        }
        var dir = Path.Combine(appData, "RumbleStreamCompanion");
        Directory.CreateDirectory(dir);
        FilePath = Path.Combine(dir, "user-settings.json");
    }

    public async Task<JsonObject> LoadAsync(CancellationToken ct = default)
    {
        await _fileLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!File.Exists(FilePath))
            {
                return new JsonObject();
            }

            await using var stream = File.OpenRead(FilePath);
            var node = await JsonNode.ParseAsync(stream, JsonNodeDefaults.CaseInsensitive, cancellationToken: ct).ConfigureAwait(false);
            return node as JsonObject ?? new JsonObject(JsonNodeDefaults.CaseInsensitive);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Failed to read user-settings.json at {Path}. Treating as empty.",
                FilePath);
            return new JsonObject(JsonNodeDefaults.CaseInsensitive);
        }
        finally
        {
            _fileLock.Release();
        }
    }

    public async Task SaveAsync(JsonObject patch, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(patch);

        await _fileLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            JsonObject current;
            if (File.Exists(FilePath))
            {
                await using var stream = File.OpenRead(FilePath);
                var node = await JsonNode.ParseAsync(stream, JsonNodeDefaults.CaseInsensitive, cancellationToken: ct).ConfigureAwait(false);
                current = node as JsonObject ?? new JsonObject(JsonNodeDefaults.CaseInsensitive);
            }
            else
            {
                current = new JsonObject(JsonNodeDefaults.CaseInsensitive);
            }

            MergeInto(current, patch);

            var options = new JsonSerializerOptions { WriteIndented = true };
            var json = current.ToJsonString(options);

            // Atomic write via temp file + move.
            var temp = FilePath + ".tmp";
            await File.WriteAllTextAsync(temp, json, ct).ConfigureAwait(false);
            File.Move(temp, FilePath, overwrite: true);

            _logger.LogInformation("User settings saved to {Path}", FilePath);
        }
        finally
        {
            _fileLock.Release();
        }
    }

    public async Task ReplaceAsync(JsonObject replacement, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(replacement);

        await _fileLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var options = new JsonSerializerOptions { WriteIndented = true };
            var json = replacement.ToJsonString(options);
            var temp = FilePath + ".tmp";
            await File.WriteAllTextAsync(temp, json, ct).ConfigureAwait(false);
            File.Move(temp, FilePath, overwrite: true);
            _logger.LogInformation("User settings replaced at {Path}", FilePath);
        }
        finally
        {
            _fileLock.Release();
        }
    }

    public JsonObject MergeWithDefaults(JsonObject defaults, JsonObject userSettings)
    {
        ArgumentNullException.ThrowIfNull(defaults);
        ArgumentNullException.ThrowIfNull(userSettings);

        // Deep clone defaults so we don't mutate the caller's object.
        var merged = (JsonObject)JsonNode.Parse(defaults.ToJsonString(), JsonNodeDefaults.CaseInsensitive)!;
        MergeInto(merged, userSettings);
        return merged;
    }

    /// <summary>
    /// One-time silent migration: detects plaintext secrets in user-settings.json,
    /// encrypts them with DPAPI, writes back ciphertext, scrubs plaintext (contracts §6).
    /// Safe to call on every startup — idempotent (already-encrypted values are skipped).
    /// Only runs on Windows where DPAPI is available.
    /// </summary>
    public async Task MigrateSecretsAsync(CancellationToken ct = default)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            _logger.LogDebug("DPAPI migration skipped — not running on Windows");
            return;
        }

        var settings = await LoadAsync(ct);
        var migrated = false;

        foreach (var path in SettingsSecrets.MaskedPaths)
        {
            var parts = path.Split('.');
            if (parts.Length != 2) continue;

            var section = parts[0];
            var key = parts[1];

            if (settings[section] is not JsonObject sectionObj) continue;
            if (sectionObj[key] is not JsonValue valueNode) continue;

            var value = valueNode.GetValue<string>();
            if (string.IsNullOrEmpty(value)) continue;
            if (DpapiSecretStore.IsEncrypted(value)) continue;

            // This is plaintext — encrypt it.
            _logger.LogInformation("Migrating plaintext secret {Path} to DPAPI", path);
            var encrypted = DpapiSecretStore.Encrypt(value);
            sectionObj[key] = encrypted;
            migrated = true;
        }

        if (migrated)
        {
            await ReplaceAsync(settings, ct);
            _logger.LogInformation("Plaintext secrets migrated to DPAPI ciphertext");
        }
    }

    /// <summary>
    /// Recursively merges <paramref name="patch"/> into <paramref name="target"/>.
    /// Nested objects are merged field-by-field. Arrays and scalars are replaced.
    /// </summary>
    private static void MergeInto(JsonObject target, JsonObject patch)
    {
        foreach (var (key, patchValue) in patch)
        {
            if (patchValue is JsonObject patchObj &&
                target[key] is JsonObject targetObj)
            {
                MergeInto(targetObj, patchObj);
            }
            else
            {
                // Replace scalars, arrays, or type-mismatched nodes.
                target[key] = patchValue?.DeepClone();
            }
        }
    }
}
