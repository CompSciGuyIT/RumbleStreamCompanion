using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using RumbleStreamCompanion.Services.UserSettings;
using Xunit;

namespace RumbleStreamCompanion.Services.Tests.UserSettings;

/// <summary>
/// Unit tests for <see cref="SettingsImportService"/>.
///
/// Each test isolates the store in a fresh temp-APPDATA directory so that
/// load/save behaviour mirrors production without cross-test interference.
/// </summary>
[Collection("AppDataSerial")]
public class SettingsImportServiceTests : IDisposable
{
    private readonly string  _tempDir;
    private readonly UserSettingsStore    _store;
    private readonly SettingsImportService _sut;

    public SettingsImportServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "rsc_imp_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        Environment.SetEnvironmentVariable("APPDATA", _tempDir);

        _store = new UserSettingsStore(NullLogger<UserSettingsStore>.Instance);
        _sut   = new SettingsImportService(
            _store,
            new StubImportDefaults(),
            NullLogger<SettingsImportService>.Instance);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { /* best effort */ }
    }

    // ── Test 1 ────────────────────────────────────────────────────────

    [Fact]
    public void Preview_Envelope_ParsesSchemaAndSections()
    {
        var payload = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["exportedAt"]    = "2026-05-07T05:30:00Z",
            ["app"]           = "RumbleStreamCompanion",
            ["appVersion"]    = "0.15.2",
            ["sections"]      = new JsonObject
            {
                ["RumbleApi"] = new JsonObject { ["BaseUrl"] = "https://rumble.com" },
                ["Polling"]   = new JsonObject { ["LiveIntervalSeconds"] = 30 },
            },
        };

        var preview = _sut.Preview(payload);

        preview.SchemaVersion.Should().Be(1);
        preview.ExportedAt.Should().Be("2026-05-07T05:30:00Z");
        preview.App.Should().Be("RumbleStreamCompanion");
        preview.AppVersion.Should().Be("0.15.2");
        preview.KnownSections.Should().Contain("RumbleApi").And.Contain("Polling");
        preview.UnknownSections.Should().BeEmpty();
        preview.Warnings.Should().BeEmpty();
        preview.Payload.Should().NotBeNull();
    }

    // ── Test 2 ────────────────────────────────────────────────────────

    [Fact]
    public void Preview_BareSections_AlsoAccepted()
    {
        // A bare payload has no "sections" wrapper — the entire object is treated as sections.
        var payload = new JsonObject
        {
            ["Polling"] = new JsonObject { ["LiveIntervalSeconds"] = 45 },
            ["Obs"]     = new JsonObject { ["Host"] = "localhost" },
        };

        var preview = _sut.Preview(payload);

        preview.KnownSections.Should().Contain("Polling").And.Contain("Obs");
        preview.UnknownSections.Should().BeEmpty();
        // Bare format produces a warning that no envelope was detected.
        preview.Warnings.Should().ContainMatch("*No envelope detected*");
        preview.Payload.Should().NotBeNull();
    }

    // ── Test 3 ────────────────────────────────────────────────────────

    [Fact]
    public void Preview_UnknownSection_ListedAsUnknown()
    {
        var payload = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["sections"]      = new JsonObject
            {
                ["RumbleApi"]    = new JsonObject { ["BaseUrl"] = "https://rumble.com" },
                ["GhostSection"] = new JsonObject { ["Foo"] = "bar" },
            },
        };

        var preview = _sut.Preview(payload);

        preview.KnownSections.Should().Contain("RumbleApi");
        preview.UnknownSections.Should().Contain("GhostSection");
        preview.Warnings.Should().ContainMatch("*GhostSection*");
    }

    // ── Test 4 ────────────────────────────────────────────────────────

    [Fact]
    public void Preview_VersionMismatch_AddsWarning()
    {
        var payload = new JsonObject
        {
            ["schemaVersion"] = 99,
            ["sections"]      = new JsonObject
            {
                ["Polling"] = new JsonObject { ["LiveIntervalSeconds"] = 20 },
            },
        };

        var preview = _sut.Preview(payload);

        preview.SchemaVersion.Should().Be(99);
        preview.Warnings.Should().ContainMatch("*Schema version mismatch*v99*v1*");
    }

    // ── Test 5 ────────────────────────────────────────────────────────

    [Fact]
    public async Task Apply_OnlyAppliesSelectedSections()
    {
        // Payload contains RumbleApi, Polling, Obs — user selects only Polling.
        var payload = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["sections"]      = new JsonObject
            {
                ["RumbleApi"] = new JsonObject { ["BaseUrl"] = "https://changed.example" },
                ["Polling"]   = new JsonObject { ["LiveIntervalSeconds"] = 99 },
                ["Obs"]       = new JsonObject { ["Host"] = "changed-host" },
            },
        };

        var result = await _sut.ApplyAsync(payload, ["Polling"]);

        result.Success.Should().BeTrue();
        result.Applied.Should().ContainSingle(s => s == "Polling");
        result.Skipped.Should().Contain("RumbleApi").And.Contain("Obs");

        // Read back; only Polling should have changed.
        var stored = await _store.LoadAsync();
        stored["Polling"]?["LiveIntervalSeconds"]?.GetValue<int>().Should().Be(99);
        stored.ContainsKey("RumbleApi").Should().BeFalse(
            "RumbleApi was not selected and should not have been written");
    }

    // ── Test 6 ────────────────────────────────────────────────────────

    [Fact]
    public async Task Apply_PreservesExistingSecrets()
    {
        // Pre-seed the store with an API key.
        await _store.SaveAsync(new JsonObject
        {
            ["RumbleApi"] = new JsonObject { ["ApiKey"] = "stored-api-key-abc" },
        });

        // Import payload intentionally omits ApiKey (as export would).
        var payload = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["sections"]      = new JsonObject
            {
                ["RumbleApi"] = new JsonObject
                {
                    ["BaseUrl"]        = "https://rumble.com",
                    ["TimeoutSeconds"] = 30,
                    // ApiKey deliberately absent
                },
            },
        };

        var result = await _sut.ApplyAsync(payload, ["RumbleApi"]);

        result.Success.Should().BeTrue();

        // The stored file should contain the original ApiKey — not cleared.
        var stored = await _store.LoadAsync();
        var apiKey = stored["RumbleApi"]?["ApiKey"]?.GetValue<string>();
        apiKey.Should().Be("stored-api-key-abc",
            "ApplyAsync must re-inject the existing secret when the import file omits it");
    }

    // ── Test 7 ────────────────────────────────────────────────────────

    [Fact]
    public async Task Apply_UnknownSection_Ignored_NotWritten()
    {
        var payload = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["sections"]      = new JsonObject
            {
                ["Polling"]      = new JsonObject { ["LiveIntervalSeconds"] = 77 },
                ["GhostSection"] = new JsonObject { ["Foo"] = "bar" },
            },
        };

        var result = await _sut.ApplyAsync(payload, ["Polling", "GhostSection"]);

        result.Success.Should().BeTrue();
        result.Applied.Should().Contain("Polling");
        // GhostSection is unknown — it must appear in Unknown, not Applied.
        result.Unknown.Should().Contain("GhostSection");
        result.Applied.Should().NotContain("GhostSection");

        // Verify GhostSection was not written to the store.
        var stored = await _store.LoadAsync();
        stored.ContainsKey("GhostSection").Should().BeFalse();
    }

    // ── Test 8 ────────────────────────────────────────────────────────

    [Fact]
    public async Task Apply_MalformedPayload_ReturnsFailure()
    {
        // Pass null payload — service must return Success=false and a warning.
        var result = await _sut.ApplyAsync(null, ["RumbleApi"]);

        result.Success.Should().BeFalse();
        result.Warnings.Should().NotBeEmpty();
        result.Applied.Should().BeEmpty();
    }

    // ── Stub ──────────────────────────────────────────────────────────

    private sealed class StubImportDefaults : IDefaultSettingsProvider
    {
        public JsonObject GetDefaults() => new()
        {
            ["RumbleApi"] = new JsonObject
            {
                ["ApiKey"]         = "",
                ["StreamKey"]      = "",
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
                ["Password"] = "",
            },
        };
    }
}
