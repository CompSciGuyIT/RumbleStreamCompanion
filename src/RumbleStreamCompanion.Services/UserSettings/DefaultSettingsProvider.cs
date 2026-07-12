using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;

namespace RumbleStreamCompanion.Services.UserSettings;

/// <summary>
/// Supplies the current application defaults (as loaded from appsettings.json) so the
/// settings endpoint can return a merged view without needing to know each Options type.
/// </summary>
public interface IDefaultSettingsProvider
{
    JsonObject GetDefaults();
}

/// <summary>
/// Exposes the baseline settings (as loaded from appsettings.json / environment) as a
/// <see cref="JsonObject"/> so the settings endpoints can merge user overrides on top.
/// Only the sections exposed to the settings UI are included.
///
/// Phase 15b.1 — section names match the actual <c>*.SectionName</c> constants used by
/// the bound options classes (e.g. <c>RumbleApi</c> for <c>RumbleApiOptions</c>) so that
/// values written to user-settings.json are picked up by the existing
/// <c>builder.Configuration.GetSection(...)</c> bindings without any extra plumbing.
///
/// Bug fix vs Phase 15a: "Alerts" corrected to "AlertRules" to match
/// <c>AlertRuleOptions.SectionName</c>. "SchemaMonitor" and "Report" added.
///
/// Phase 15b.2.1 — empty-array fields in appsettings.json (e.g. <c>"ObsActions": []</c>)
/// are surfaced by <see cref="IConfiguration"/> as a leaf section with <c>Value == ""</c>
/// and zero children, indistinguishable from a genuine empty string. The export pipeline
/// previously coerced this to <c>""</c>, polluting the user's exported JSON. We now
/// consult a known-list-paths set so leafs at those paths render as <see cref="JsonArray"/>
/// instead of an empty string. Add new entries below if more <c>List&lt;T&gt;</c>
/// fields with empty defaults are surfaced to the settings UI.
/// </summary>
public sealed class DefaultSettingsProvider : IDefaultSettingsProvider
{
    private readonly IConfiguration _configuration;

    // Sections surfaced in the settings UI. Names MUST match the SectionName constants
    // on the bound options classes exactly — they are used as JSON property keys both in
    // the GET response and in the user-settings.json patch file.
    private static readonly string[] ExposedSections =
    [
        "RumbleApi",
        "Polling",
        "Obs",
        "Watchdog",
        "AlertRules",    // was "Alerts" in 15a (bug fix)
        "Session",
        "Overlay",
        "SchemaMonitor", // added in 15b.1
        "Report",        // added in 15b.1
        "ChatCommands",  // added for the chat command subsystem (D.6)
        "ChatGames",     // added for the chat games subsystem (D.6)
    ];

    // Configuration paths whose default value is a list. When the section appears in
    // appsettings.json as an empty array (`[]`), IConfiguration represents it as a
    // leaf with Value = "" and no children — the same shape as a genuine empty string.
    // Without this set, the export would emit `"ObsActions": ""` instead of `[]`,
    // which is the schema bug the 15b.2.1 export verified.
    //
    // Path syntax:
    //   Section:Property                          for top-level list properties
    //   Section:ListProperty:*:NestedListProperty for list-element list properties
    // The "*" wildcard matches any numeric array index segment.
    private static readonly HashSet<string> KnownListPaths = new(StringComparer.OrdinalIgnoreCase)
    {
        "AlertRules:Rules:*:ObsActions",
        "Overlay:AllowedOrigins",
        "ChatCommands:ModeratorBadges",
        "ChatCommands:DisabledCommands",
    };

    /// <summary>
    /// Initialises the provider with the application configuration root.
    /// </summary>
    public DefaultSettingsProvider(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    /// <summary>
    /// Returns a <see cref="JsonObject"/> containing one key per exposed section,
    /// where each value is the section's current appsettings values converted to JSON.
    /// Sections that do not exist in the configuration are omitted.
    /// </summary>
    public JsonObject GetDefaults()
    {
        var root = new JsonObject();

        foreach (var section in ExposedSections)
        {
            var cfgSection = _configuration.GetSection(section);
            if (!cfgSection.Exists()) continue;

            var node = ConvertSection(cfgSection);
            if (node is not null)
            {
                root[section] = node;
            }
        }

        return root;
    }

    private static JsonNode? ConvertSection(IConfigurationSection section)
    {
        var children = section.GetChildren().ToList();

        if (children.Count == 0)
        {
            // Leaf value — but this also covers IConfiguration's representation of
            // empty arrays (`[]`), which arrive as Value = "" with no children.
            var value = section.Value;

            // 15b.2.1: known list paths render as empty arrays, never as empty strings.
            if (string.IsNullOrEmpty(value) && IsKnownListPath(section.Path))
            {
                return new JsonArray();
            }

            if (value is null) return null;
            if (bool.TryParse(value, out var b)) return JsonValue.Create(b);
            if (int.TryParse(value, out var i))  return JsonValue.Create(i);
            if (double.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var d))
                return JsonValue.Create(d);
            return JsonValue.Create(value);
        }

        // Determine whether this section is an array (numeric keys starting at 0).
        bool isArray = children.All(c => int.TryParse(c.Key, out _));
        if (isArray)
        {
            var arr = new JsonArray();
            foreach (var child in children.OrderBy(c => int.Parse(c.Key)))
            {
                var converted = ConvertSection(child);
                arr.Add(converted);
            }
            return arr;
        }

        var obj = new JsonObject();
        foreach (var child in children)
        {
            var converted = ConvertSection(child);
            if (converted is not null)
            {
                obj[child.Key] = converted;
            }
        }
        return obj;
    }

    /// <summary>
    /// Returns <see langword="true"/> if <paramref name="configPath"/> matches one of
    /// <see cref="KnownListPaths"/>, treating any numeric segment as a wildcard.
    /// IConfiguration paths use ':' as the separator (e.g. <c>"AlertRules:Rules:0:ObsActions"</c>).
    /// </summary>
    private static bool IsKnownListPath(string configPath)
    {
        if (string.IsNullOrEmpty(configPath)) return false;

        var actualSegments = configPath.Split(':');

        foreach (var pattern in KnownListPaths)
        {
            var patternSegments = pattern.Split(':');
            if (patternSegments.Length != actualSegments.Length) continue;

            bool match = true;
            for (int i = 0; i < patternSegments.Length; i++)
            {
                var p = patternSegments[i];
                var a = actualSegments[i];
                if (p == "*")
                {
                    // Wildcard segment must be a numeric array index.
                    if (!int.TryParse(a, out _)) { match = false; break; }
                }
                else if (!string.Equals(p, a, StringComparison.OrdinalIgnoreCase))
                {
                    match = false; break;
                }
            }

            if (match) return true;
        }

        return false;
    }
}
