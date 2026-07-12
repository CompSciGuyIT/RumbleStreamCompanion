using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Core.Interfaces;
using RumbleStreamCompanion.Core.Models.Diagnostics;
using RumbleStreamCompanion.Core.Models.Events;
using RumbleStreamCompanion.Core.Models.RumbleApi;
using RumbleStreamCompanion.Core.Models.Session;

namespace RumbleStreamCompanion.Services;

/// <summary>
/// Inspects every successful API response for schema drift by building a JSON-path fingerprint
/// and diffing against a stored baseline. Emits <see cref="ApiSchemaDriftDetected"/> and
/// <see cref="ApiHealthChanged"/> events when changes are detected.
/// </summary>
public sealed class SchemaMonitorService : ISchemaMonitorService
{
    private readonly SessionStore _sessionStore;
    private readonly ILogger<SchemaMonitorService> _logger;
    private readonly SchemaMonitorOptions _options;

    // Baseline fingerprint: path → JsonValueKind (e.g. "followers.num_followers" → Number).
    private Dictionary<string, JsonValueKind>? _baseline;
    private DateTimeOffset? _baselineDate;

    // Track per-feature health so we can emit transitions.
    private readonly Dictionary<string, bool> _featureHealth = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The date the baseline was established.</summary>
    public DateTimeOffset? BaselineDate => _baselineDate;

    /// <summary>Returns the current baseline fingerprint (path → type), or null if not yet established.</summary>
    public IReadOnlyDictionary<string, JsonValueKind>? Baseline => _baseline;

    public SchemaMonitorService(
        SessionStore sessionStore,
        IOptions<SchemaMonitorOptions> options,
        ILogger<SchemaMonitorService> logger)
    {
        _sessionStore = sessionStore;
        _options = options.Value;
        _logger = logger;
    }

    /// <inheritdoc />
    public void Inspect(RumbleLivestreamResponse response)
    {
        var currentFingerprint = BuildFingerprint(response);

        // First poll — store as baseline.
        if (_baseline is null)
        {
            _baseline = currentFingerprint;
            _baselineDate = DateTimeOffset.UtcNow;
            _logger.LogInformation("Schema baseline established with {Count} paths", _baseline.Count);
            InitializeFeatureHealth();
            return;
        }

        // Diff current against baseline.
        var added = new List<string>();
        var removed = new List<string>();
        var typeChanged = new List<string>();

        // Check for new and type-changed paths.
        foreach (var (path, kind) in currentFingerprint)
        {
            if (!_baseline.TryGetValue(path, out var baselineKind))
            {
                added.Add(path);
            }
            else if (baselineKind != kind)
            {
                typeChanged.Add(path);
            }
        }

        // Check for removed paths.
        foreach (var (path, _) in _baseline)
        {
            if (!currentFingerprint.ContainsKey(path))
            {
                removed.Add(path);
            }
        }

        if (added.Count == 0 && removed.Count == 0 && typeChanged.Count == 0)
            return;

        // Drift detected — determine affected features.
        var affectedFeatures = MapAffectedFeatures(removed, typeChanged);

        _logger.LogWarning(
            "Schema drift detected: {Added} added, {Removed} removed, {Changed} type-changed. Affected: [{Features}]",
            added.Count, removed.Count, typeChanged.Count,
            string.Join(", ", affectedFeatures));

        // Emit ApiSchemaDriftDetected event.
        var driftEvent = new ApiSchemaDriftDetected
        {
            AddedFields = added,
            RemovedFields = removed,
            ChangedTypeFields = typeChanged,
            AffectedFeatures = affectedFeatures,
            OccurredAt = DateTimeOffset.UtcNow
        };
        _sessionStore.ProcessEvent(driftEvent);

        // Record a health entry.
        _sessionStore.AddHealthEntry(new ApiHealthEntry
        {
            Timestamp = DateTimeOffset.UtcNow,
            Severity = removed.Count > 0 || typeChanged.Count > 0
                ? DiagnosticSeverity.Warning
                : DiagnosticSeverity.Info,
            Category = DiagnosticCategory.SchemaDrift,
            Message = $"Schema drift: +{added.Count} added, -{removed.Count} removed, ~{typeChanged.Count} type-changed. Affected: [{string.Join(", ", affectedFeatures)}]"
        });

        // Emit per-feature health transitions.
        EmitFeatureHealthChanges(affectedFeatures);

        // Archive the raw payload snapshot.
        ArchiveSnapshot(response);

        // Update baseline with added paths (low risk — we absorb new fields).
        // Removed and type-changed paths remain in the baseline so future polls
        // continue to report drift until the operator acknowledges or the baseline resets.
        foreach (var path in added)
        {
            _baseline[path] = currentFingerprint[path];
        }
    }

    /// <summary>
    /// Resets the baseline so the next <see cref="Inspect"/> call establishes a fresh one.
    /// Useful for manual baseline refresh from the operator dashboard.
    /// </summary>
    public void ResetBaseline()
    {
        _baseline = null;
        _baselineDate = null;
        _featureHealth.Clear();
        _logger.LogInformation("Schema baseline reset");
    }

    // ── Fingerprinting ──────────────────────────────────────────────

    /// <summary>
    /// Builds a flat map of (dotted JSON path → JsonValueKind) from the deserialized response.
    /// Walks the known model properties and extension data dictionaries recursively.
    /// </summary>
    public static Dictionary<string, JsonValueKind> BuildFingerprint(RumbleLivestreamResponse response)
    {
        var paths = new Dictionary<string, JsonValueKind>(StringComparer.Ordinal);

        // Re-serialize to JSON then walk the tree — this captures both typed properties
        // and extension data in a single pass.
        var json = JsonSerializer.Serialize(response);
        using var doc = JsonDocument.Parse(json);
        WalkElement(doc.RootElement, "", paths);

        return paths;
    }

    private static void WalkElement(JsonElement element, string prefix, Dictionary<string, JsonValueKind> paths)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var prop in element.EnumerateObject())
                {
                    var path = string.IsNullOrEmpty(prefix) ? prop.Name : $"{prefix}.{prop.Name}";
                    WalkElement(prop.Value, path, paths);
                }
                break;

            case JsonValueKind.Array:
                // Record the array itself.
                paths[prefix] = JsonValueKind.Array;
                // Walk the first element to capture the item schema.
                var index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    if (index == 0)
                    {
                        WalkElement(item, $"{prefix}[0]", paths);
                    }
                    index++;
                    break; // Only inspect the first element.
                }
                break;

            default:
                // Leaf value (string, number, boolean, null).
                paths[prefix] = element.ValueKind;
                break;
        }
    }

    // ── Feature Mapping ─────────────────────────────────────────────

    /// <summary>
    /// Known JSON paths grouped by feature. Used to determine which features are affected
    /// when a path is removed or type-changed.
    /// </summary>
    private static readonly Dictionary<string, string[]> FeaturePathMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Followers"] =
        [
            "followers", "followers.num_followers", "followers.num_followers_total",
            "followers.latest_follower", "followers.recent_followers"
        ],
        ["Subscribers"] =
        [
            "subscribers", "subscribers.num_subscribers",
            "subscribers.latest_subscriber", "subscribers.recent_subscribers"
        ],
        ["Gifted Subs"] =
        [
            "gifted_subs", "gifted_subs.num_gifted_subs",
            "gifted_subs.latest_gifted_sub", "gifted_subs.recent_gifted_subs"
        ],
        ["Chat"] =
        [
            "livestreams[0].chat", "livestreams[0].chat.latest_message",
            "livestreams[0].chat.recent_messages"
        ],
        ["Rants"] =
        [
            "livestreams[0].chat.latest_rant", "livestreams[0].chat.recent_rants"
        ],
        ["Viewer Count"] =
        [
            "livestreams[0].watching_now"
        ],
        ["Stream Status"] =
        [
            "livestreams[0].is_live", "livestreams[0].id", "livestreams[0].title",
            "livestreams[0].created_on"
        ]
    };

    private static List<string> MapAffectedFeatures(List<string> removed, List<string> typeChanged)
    {
        var affected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var riskyPaths = removed.Concat(typeChanged);

        foreach (var path in riskyPaths)
        {
            foreach (var (feature, knownPaths) in FeaturePathMap)
            {
                foreach (var known in knownPaths)
                {
                    // Match if the changed path starts with a known feature path.
                    if (path.Equals(known, StringComparison.Ordinal) ||
                        path.StartsWith(known + ".", StringComparison.Ordinal) ||
                        path.StartsWith(known + "[", StringComparison.Ordinal))
                    {
                        affected.Add(feature);
                    }
                }
            }
        }

        return [.. affected];
    }

    // ── Feature Health Transitions ──────────────────────────────────

    private void InitializeFeatureHealth()
    {
        foreach (var feature in FeaturePathMap.Keys)
        {
            _featureHealth[feature] = true;
        }
    }

    private void EmitFeatureHealthChanges(List<string> affectedFeatures)
    {
        foreach (var feature in affectedFeatures)
        {
            var wasHealthy = _featureHealth.GetValueOrDefault(feature, true);
            if (wasHealthy)
            {
                _featureHealth[feature] = false;

                _sessionStore.ProcessEvent(new ApiHealthChanged
                {
                    Feature = feature,
                    IsHealthy = false,
                    Reason = "Schema drift detected — field(s) removed or type changed",
                    DetectedAt = DateTimeOffset.UtcNow
                });

                _logger.LogWarning("Feature degraded: {Feature}", feature);
            }
        }
    }

    // ── Snapshot Archiving ──────────────────────────────────────────

    private void ArchiveSnapshot(RumbleLivestreamResponse response)
    {
        try
        {
            var dir = _options.SnapshotDirectory;
            Directory.CreateDirectory(dir);

            var timestamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss");
            var filePath = Path.Combine(dir, $"drift-{timestamp}.json");

            var json = JsonSerializer.Serialize(response, new JsonSerializerOptions
            {
                WriteIndented = true
            });

            File.WriteAllText(filePath, json);
            _logger.LogInformation("Schema drift snapshot saved to {Path}", filePath);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to save schema drift snapshot");
        }
    }
}
