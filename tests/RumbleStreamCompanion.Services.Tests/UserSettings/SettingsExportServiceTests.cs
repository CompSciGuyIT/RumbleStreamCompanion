using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using RumbleStreamCompanion.Services.UserSettings;
using Xunit;

namespace RumbleStreamCompanion.Services.Tests.UserSettings;

/// <summary>
/// Unit tests for <see cref="SettingsExportService"/>.
///
/// Each test spins up a real <see cref="UserSettingsStore"/> pointed at a fresh
/// temp-APPDATA directory so that load/save behaviour matches production.
/// A <see cref="StubExportDefaults"/> provides deterministic defaults including
/// values for all three secret fields, letting us assert their absence in the export.
/// </summary>
[Collection("AppDataSerial")]
public class SettingsExportServiceTests : IDisposable
{
    private readonly string  _tempDir;
    private readonly UserSettingsStore _store;
    private readonly SettingsExportService _sut;

    public SettingsExportServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "rsc_exp_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        Environment.SetEnvironmentVariable("APPDATA", _tempDir);

        _store = new UserSettingsStore(NullLogger<UserSettingsStore>.Instance);
        _sut   = new SettingsExportService(
            _store,
            new StubExportDefaults(),
            NullLogger<SettingsExportService>.Instance);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { /* best effort */ }
    }

    // ── Test 1 ────────────────────────────────────────────────────────

    [Fact]
    public async Task Build_HasMetadataEnvelope()
    {
        var export = await _sut.BuildExportAsync();

        export["schemaVersion"]!.GetValue<int>().Should().Be(1);

        var exportedAt = export["exportedAt"]!.GetValue<string>();
        DateTimeOffset.TryParse(exportedAt, out var parsed).Should().BeTrue(
            "exportedAt should be a round-trippable ISO-8601 timestamp");
        parsed.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));

        export["app"]!.GetValue<string>().Should().Be("RumbleStreamCompanion");

        // appVersion comes from the test assembly; just verify the key exists and is not null.
        export["appVersion"].Should().NotBeNull();

        // sections must be present.
        export["sections"].Should().BeOfType<JsonObject>();
    }

    // ── Test 2 ────────────────────────────────────────────────────────

    [Fact]
    public async Task Build_StripsApiKey()
    {
        // defaults contain RumbleApi.ApiKey = "secret-api-key"
        var export   = await _sut.BuildExportAsync();
        var sections = (JsonObject)export["sections"]!;
        var rumble   = (JsonObject?)sections["RumbleApi"];

        rumble.Should().NotBeNull();
        rumble!.ContainsKey("ApiKey").Should().BeFalse(
            "ApiKey is a secret and must be omitted entirely from the export");
    }

    // ── Test 3 ────────────────────────────────────────────────────────

    [Fact]
    public async Task Build_StripsObsPassword()
    {
        var export   = await _sut.BuildExportAsync();
        var sections = (JsonObject)export["sections"]!;
        var obs      = (JsonObject?)sections["Obs"];

        obs.Should().NotBeNull();
        obs!.ContainsKey("Password").Should().BeFalse(
            "Obs.Password is a secret and must be omitted entirely from the export");
    }

    // ── Test 4 ────────────────────────────────────────────────────────

    [Fact]
    public async Task Build_StripsStreamKey()
    {
        var export   = await _sut.BuildExportAsync();
        var sections = (JsonObject)export["sections"]!;
        var rumble   = (JsonObject?)sections["RumbleApi"];

        rumble.Should().NotBeNull();
        rumble!.ContainsKey("StreamKey").Should().BeFalse(
            "RumbleApi.StreamKey is a secret and must be omitted entirely from the export");
    }

    // ── Test 5 ────────────────────────────────────────────────────────

    [Fact]
    public async Task Build_PreservesNonSecretFields()
    {
        var export   = await _sut.BuildExportAsync();
        var sections = (JsonObject)export["sections"]!;

        // RumbleApi.BaseUrl should survive.
        var rumble  = (JsonObject?)sections["RumbleApi"];
        rumble.Should().NotBeNull();
        rumble!["BaseUrl"]!.GetValue<string>().Should().Be("https://rumble.com");

        // Polling.LiveIntervalSeconds should survive.
        var polling = (JsonObject?)sections["Polling"];
        polling.Should().NotBeNull();
        polling!["LiveIntervalSeconds"]!.GetValue<int>().Should().Be(15);

        // AlertRules.Rules array should survive (even if empty).
        var alertRules = (JsonObject?)sections["AlertRules"];
        alertRules.Should().NotBeNull();
        alertRules!["Rules"].Should().BeOfType<JsonArray>();
    }

    // ── Stub ──────────────────────────────────────────────────────────

    private sealed class StubExportDefaults : IDefaultSettingsProvider
    {
        public JsonObject GetDefaults() => new()
        {
            ["RumbleApi"] = new JsonObject
            {
                ["ApiKey"]         = "secret-api-key",
                ["StreamKey"]      = "secret-stream-key",
                ["BaseUrl"]        = "https://rumble.com",
                ["TimeoutSeconds"] = 30,
            },
            ["Polling"] = new JsonObject
            {
                ["LiveIntervalSeconds"]    = 15,
                ["OfflineIntervalSeconds"] = 60,
            },
            ["Obs"] = new JsonObject
            {
                ["Enabled"]  = false,
                ["Host"]     = "localhost",
                ["Port"]     = 4455,
                ["Password"] = "obs-secret-password",
            },
            ["AlertRules"] = new JsonObject
            {
                ["Rules"] = new JsonArray(),
            },
        };
    }
}
