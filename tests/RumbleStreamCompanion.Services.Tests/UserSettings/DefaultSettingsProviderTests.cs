using System.Collections.Generic;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using RumbleStreamCompanion.Services.UserSettings;

namespace RumbleStreamCompanion.Services.Tests.UserSettings;

/// <summary>
/// Regression tests for <see cref="DefaultSettingsProvider"/>'s handling of empty
/// arrays in appsettings.json. Without the 15b.2.1 fix, <c>"ObsActions": []</c>
/// surfaces as <c>"ObsActions": ""</c> in the export, polluting the user's exported
/// JSON and silently changing the AlertRule schema.
/// </summary>
public sealed class DefaultSettingsProviderTests
{
    private static IConfiguration BuildConfig(Dictionary<string, string?> values)
        => new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    [Fact]
    public void EmptyObsActions_RenderAsJsonArray_NotEmptyString()
    {
        // Configuration shape mirrors how appsettings.json's `"ObsActions": []`
        // is materialised by IConfigurationBuilder.
        var config = BuildConfig(new Dictionary<string, string?>
        {
            ["AlertRules:Rules:0:EventType"]         = "FollowerAdded",
            ["AlertRules:Rules:0:Enabled"]           = "true",
            ["AlertRules:Rules:0:CooldownMs"]        = "2000",
            ["AlertRules:Rules:0:OverlayDurationMs"] = "5000",
            ["AlertRules:Rules:0:Priority"]          = "1",
            ["AlertRules:Rules:0:ObsActions"]        = "", // shape that `[]` produces
        });

        var defaults = new DefaultSettingsProvider(config).GetDefaults();

        var rule = defaults["AlertRules"]!["Rules"]![0]!.AsObject();
        var obsActions = rule["ObsActions"];

        obsActions.Should().NotBeNull();
        obsActions.Should().BeOfType<JsonArray>(
            "ObsActions should be a JsonArray, not a JsonValue (string)");
        obsActions!.AsArray().Count.Should().Be(0);
    }

    [Fact]
    public void PopulatedObsActions_StillRenderAsJsonArray()
    {
        // Sanity: a non-empty list still serialises correctly through ConvertSection.
        var config = BuildConfig(new Dictionary<string, string?>
        {
            ["AlertRules:Rules:0:EventType"]      = "RantReceived",
            ["AlertRules:Rules:0:ObsActions:0"]   = "ToggleSource:flames",
            ["AlertRules:Rules:0:ObsActions:1"]   = "PlaySound:rant",
        });

        var defaults = new DefaultSettingsProvider(config).GetDefaults();

        var obsActions = defaults["AlertRules"]!["Rules"]![0]!["ObsActions"]!.AsArray();
        obsActions.Count.Should().Be(2);
        obsActions[0]!.GetValue<string>().Should().Be("ToggleSource:flames");
        obsActions[1]!.GetValue<string>().Should().Be("PlaySound:rant");
    }

    [Fact]
    public void EmptyAllowedOrigins_RendersAsJsonArray()
    {
        // Overlay.AllowedOrigins is the other known list path covered by the fix.
        var config = BuildConfig(new Dictionary<string, string?>
        {
            ["Overlay:Port"]           = "19850",
            ["Overlay:AllowedOrigins"] = "",
        });

        var defaults = new DefaultSettingsProvider(config).GetDefaults();

        defaults["Overlay"]!["AllowedOrigins"].Should().BeOfType<JsonArray>();
    }

    [Fact]
    public void EmptyStringForUnknownPath_StillRendersAsString()
    {
        // Guard: only the explicitly-listed list paths are coerced. A genuine empty
        // string field elsewhere should round-trip as an empty string.
        var config = BuildConfig(new Dictionary<string, string?>
        {
            ["RumbleApi:BaseUrl"]        = "https://rumble.com/-livestream-api/get-data",
            ["RumbleApi:TimeoutSeconds"] = "5",
            ["RumbleApi:ApiKey"]         = "", // empty string, NOT a known list path
        });

        var defaults = new DefaultSettingsProvider(config).GetDefaults();
        var apiKey = defaults["RumbleApi"]!["ApiKey"];

        apiKey.Should().NotBeNull();
        apiKey.Should().BeAssignableTo<JsonValue>();
        apiKey.Should().NotBeOfType<JsonArray>();
        apiKey!.GetValue<string>().Should().Be("");
    }
}
