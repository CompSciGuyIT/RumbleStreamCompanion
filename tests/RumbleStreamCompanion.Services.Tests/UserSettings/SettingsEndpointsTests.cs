using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using RumbleStreamCompanion.Api;
using RumbleStreamCompanion.Services.UserSettings;
using Xunit;

namespace RumbleStreamCompanion.Services.Tests.UserSettings;

/// <summary>
/// Spins up a minimal WebApplication hosting only the settings endpoints and
/// stubbed validator / default provider, then exercises every route over HTTP.
///
/// Phase 15b.1 additions:
///   - <see cref="StubObsValidator"/> registered for <see cref="IObsValidator"/>
///   - Validate_Obs_DelegatesToValidator
///   - Validate_Obs_FallsBackToStoredHost
///   - Put_PersistsAlertRules
///   - Put_MasksObsPassword
///   - <see cref="StubDefaults"/> extended with an Obs section so OBS tests work cleanly
///
/// Phase 15b.2 additions:
///   - <see cref="StubExportService"/> registered for <see cref="ISettingsExportService"/>
///   - <see cref="StubImportService"/> registered for <see cref="ISettingsImportService"/>
///   - Export_ReturnsEnvelopeAndStripsSecrets
///   - ImportPreview_ReturnsKnownAndUnknownSections
///   - ImportApply_AppliesSelectedSection
///
/// Section names match the bound options classes:
///   RumbleApi  → RumbleApiOptions
///   Polling    → PollingOptions
///   Obs        → ObsOptions
///   AlertRules → AlertRuleOptions
/// </summary>
[Collection("AppDataSerial")]
public class SettingsEndpointsTests : IAsyncLifetime
{
    private WebApplication _app    = null!;
    private HttpClient     _client = null!;
    private string         _tempDir = null!;

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "rsc_ep_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        Environment.SetEnvironmentVariable("APPDATA", _tempDir);

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        builder.Services.AddSingleton<IUserSettingsStore>(
            new UserSettingsStore(NullLogger<UserSettingsStore>.Instance));
        builder.Services.AddSingleton<IDefaultSettingsProvider, StubDefaults>();
        builder.Services.AddSingleton<ISettingsValidator,       StubValidator>();
        builder.Services.AddSingleton<IObsValidator,            StubObsValidator>();
        builder.Services.AddSingleton<ISettingsExportService,   StubExportService>();
        builder.Services.AddSingleton<ISettingsImportService,   StubImportService>();

        _app = builder.Build();
        _app.MapSettingsEndpoints();

        await _app.StartAsync();
        var addr = _app.Urls.First();
        _client = new HttpClient { BaseAddress = new Uri(addr) };
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
        try { Directory.Delete(_tempDir, recursive: true); } catch { /* best effort */ }
    }

    // ── Existing 15a tests (verbatim) ─────────────────────────────────

    [Fact]
    public async Task Get_ReturnsDefaults_WhenNoUserFileExists()
    {
        var resp = await _client.GetAsync("/api/settings/");
        resp.StatusCode.Should().Be(HttpStatusCode.OK);

        var json = await resp.Content.ReadFromJsonAsync<JsonObject>();
        json!["Polling"]!["LiveIntervalSeconds"]!.GetValue<int>().Should().Be(15);
    }

    [Fact]
    public async Task Get_MasksApiKey_WhenConfigured()
    {
        // Save a key first.
        var put = await _client.PutAsJsonAsync("/api/settings/", new
        {
            RumbleApi = new { ApiKey = "rumble_live_abcdef1234" }
        });
        put.IsSuccessStatusCode.Should().BeTrue();

        var resp = await _client.GetFromJsonAsync<JsonObject>("/api/settings/");
        var key  = resp!["RumbleApi"]!["ApiKey"]!.GetValue<string>();
        key.Should().EndWith("1234");
        key.Should().Contain("\u2022");
        key.Should().NotContain("rumble_live_abcdef");
    }

    [Fact]
    public async Task Put_MergesFieldByField()
    {
        await _client.PutAsJsonAsync("/api/settings/", new
        {
            RumbleApi = new { ApiKey = "original" },
            Polling   = new { LiveIntervalSeconds = 30 }
        });

        await _client.PutAsJsonAsync("/api/settings/", new
        {
            Polling = new { LiveIntervalSeconds = 60 }
        });

        var resp = await _client.GetFromJsonAsync<JsonObject>("/api/settings/");
        resp!["Polling"]!["LiveIntervalSeconds"]!.GetValue<int>().Should().Be(60);

        // Key should still be masked (and still stored).
        var key = resp["RumbleApi"]!["ApiKey"]!.GetValue<string>();
        key.Should().EndWith("inal");
    }

    [Fact]
    public async Task Put_IgnoresMaskedPlaceholder()
    {
        // Save a real key.
        await _client.PutAsJsonAsync("/api/settings/", new
        {
            RumbleApi = new { ApiKey = "real-secret-12345" }
        });

        // Client echoes back the masked placeholder (simulating a save with unchanged key field).
        var masked = new string('\u2022', 8) + "2345";
        await _client.PutAsJsonAsync("/api/settings/", new
        {
            RumbleApi = new { ApiKey = masked },
            Polling   = new { LiveIntervalSeconds = 42 }
        });

        // Real key should be preserved, poll interval updated.
        var resp = await _client.GetFromJsonAsync<JsonObject>("/api/settings/");
        resp!["Polling"]!["LiveIntervalSeconds"]!.GetValue<int>().Should().Be(42);
        var key = resp["RumbleApi"]!["ApiKey"]!.GetValue<string>();
        key.Should().EndWith("2345");
    }

    [Fact]
    public async Task Reset_ClearsUserFile()
    {
        await _client.PutAsJsonAsync("/api/settings/", new
        {
            RumbleApi = new { ApiKey = "to-be-cleared" }
        });

        var resetResp = await _client.PostAsync("/api/settings/reset", null);
        resetResp.IsSuccessStatusCode.Should().BeTrue();

        var resp = await _client.GetFromJsonAsync<JsonObject>("/api/settings/");
        // After reset, merged == defaults, which has empty ApiKey.
        resp!["RumbleApi"]!["ApiKey"]!.GetValue<string>().Should().BeEmpty();
    }

    [Fact]
    public async Task Validate_DelegatesToValidator()
    {
        var resp = await _client.PostAsJsonAsync("/api/settings/validate", new
        {
            RumbleApi = new { ApiKey = "any-key" }
        });

        var body = await resp.Content.ReadFromJsonAsync<ValidationResult>();
        body!.Ok.Should().BeTrue(); // stub always returns true
    }

    // ── Phase 15b.1 new tests ─────────────────────────────────────────

    [Fact]
    public async Task Validate_Obs_DelegatesToValidator()
    {
        var resp = await _client.PostAsJsonAsync("/api/settings/validate/obs", new
        {
            Obs = new { Host = "127.0.0.1", Port = 4455 }
        });

        resp.IsSuccessStatusCode.Should().BeTrue();
        var body = await resp.Content.ReadFromJsonAsync<ValidationResult>();
        body!.Ok.Should().BeTrue(); // StubObsValidator always returns true
    }

    [Fact]
    public async Task Validate_Obs_FallsBackToStoredHost()
    {
        // First, store an Obs section so fallback has something to read.
        await _client.PutAsJsonAsync("/api/settings/", new
        {
            Obs = new { Host = "myhost.local", Port = 4455 }
        });

        // POST with an empty body — endpoint must fall back to stored host.
        var resp = await _client.PostAsJsonAsync("/api/settings/validate/obs", new { });

        resp.IsSuccessStatusCode.Should().BeTrue();
        var body = await resp.Content.ReadFromJsonAsync<ValidationResult>();
        // StubObsValidator always returns Ok = true; if fallback failed the host would
        // be empty and the endpoint returns Ok = false with "OBS host not configured."
        body!.Ok.Should().BeTrue();
    }

    [Fact]
    public async Task Put_PersistsAlertRules()
    {
        var putResp = await _client.PutAsJsonAsync("/api/settings/", new
        {
            AlertRules = new
            {
                Rules = new[]
                {
                    new { EventType = "FollowerAdded", Enabled = true }
                }
            }
        });

        putResp.IsSuccessStatusCode.Should().BeTrue();

        var resp = await _client.GetFromJsonAsync<JsonObject>("/api/settings/");
        var rules = resp!["AlertRules"]!["Rules"] as JsonArray;
        rules.Should().NotBeNull();
        rules!.Count.Should().Be(1);
        rules[0]!["EventType"]!.GetValue<string>().Should().Be("FollowerAdded");
        rules[0]!["Enabled"]!.GetValue<bool>().Should().BeTrue();
    }

    [Fact]
    public async Task Put_MasksObsPassword()
    {
        var putResp = await _client.PutAsJsonAsync("/api/settings/", new
        {
            Obs = new { Password = "secret-pw" }
        });

        putResp.IsSuccessStatusCode.Should().BeTrue();

        var resp     = await _client.GetFromJsonAsync<JsonObject>("/api/settings/");
        var password = resp!["Obs"]!["Password"]!.GetValue<string>();

        // Mask format: 8 bullets + last 4 chars of the real value.
        password.Should().EndWith("t-pw");
        password.Should().Contain("\u2022");
        password.Should().NotContain("secret");
    }

    // ── Phase 15b.2 new tests ─────────────────────────────────────────

    [Fact]
    public async Task Export_ReturnsEnvelopeAndStripsSecrets()
    {
        var resp = await _client.GetAsync("/api/settings/export");

        resp.IsSuccessStatusCode.Should().BeTrue();

        // Content-Disposition must be set for browser download.
        resp.Content.Headers.ContentDisposition?.DispositionType.Should().Be("attachment");
        resp.Content.Headers.ContentDisposition?.FileName.Should().Contain("settings");

        var body = await resp.Content.ReadFromJsonAsync<JsonObject>();

        // Envelope fields.
        body!["schemaVersion"]!.GetValue<int>().Should().Be(1);
        body["app"]!.GetValue<string>().Should().Be("RumbleStreamCompanion");

        // Secrets must be absent — StubExportService builds a payload with no secret keys.
        var sections = (JsonObject?)body["sections"];
        sections.Should().NotBeNull();
        var rumble = (JsonObject?)sections!["RumbleApi"];
        rumble.Should().NotBeNull();
        rumble!.ContainsKey("ApiKey").Should().BeFalse(
            "StubExportService must strip ApiKey from the export payload");
    }

    [Fact]
    public async Task ImportPreview_ReturnsKnownAndUnknownSections()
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

        var resp = await _client.PostAsJsonAsync("/api/settings/import/preview", payload);
        resp.IsSuccessStatusCode.Should().BeTrue();

        var preview = await resp.Content.ReadFromJsonAsync<JsonObject>();
        preview.Should().NotBeNull();

        var known   = preview!["KnownSections"]   as JsonArray;
        var unknown = preview["UnknownSections"] as JsonArray;

        known.Should().NotBeNull();
        unknown.Should().NotBeNull();

        known!.Select(n => n!.GetValue<string>())
            .Should().Contain("RumbleApi");
        unknown!.Select(n => n!.GetValue<string>())
            .Should().Contain("GhostSection");
    }

    [Fact]
    public async Task ImportApply_AppliesSelectedSection()
    {
        var body = new JsonObject
        {
            ["payload"]  = new JsonObject
            {
                ["schemaVersion"] = 1,
                ["sections"]      = new JsonObject
                {
                    ["Polling"] = new JsonObject { ["LiveIntervalSeconds"] = 77 },
                },
            },
            ["sections"] = new JsonArray { "Polling" },
        };

        var resp = await _client.PostAsJsonAsync("/api/settings/import/apply", body);
        resp.IsSuccessStatusCode.Should().BeTrue();

        var result = await resp.Content.ReadFromJsonAsync<JsonObject>();
        result.Should().NotBeNull();
        result!["Success"]!.GetValue<bool>().Should().BeTrue();

        var applied = result["Applied"] as JsonArray;
        applied.Should().NotBeNull();
        applied!.Select(n => n!.GetValue<string>()).Should().Contain("Polling");
    }

    // ── Stubs ─────────────────────────────────────────────────────────

    private sealed class StubDefaults : IDefaultSettingsProvider
    {
        public JsonObject GetDefaults() => new()
        {
            ["RumbleApi"] = new JsonObject
            {
                ["ApiKey"]  = "",
                ["BaseUrl"] = "https://rumble.com",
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
            ["AlertRules"] = new JsonObject
            {
                ["Rules"] = new JsonArray(),
            },
        };
    }

    private sealed class StubValidator : ISettingsValidator
    {
        public Task<ValidationResult> ValidateRumbleAsync(
            string apiKey,
            string? baseUrl,
            CancellationToken ct = default)
            => Task.FromResult(new ValidationResult(true, "stub ok", 200));
    }

    private sealed class StubObsValidator : IObsValidator
    {
        public Task<ValidationResult> ValidateObsAsync(
            string host,
            int port,
            CancellationToken ct = default)
            => Task.FromResult(new ValidationResult(true, "stub obs ok"));
    }

    /// <summary>
    /// Returns a pre-built export envelope without secrets, bypassing the real service logic.
    /// Used by <see cref="Export_ReturnsEnvelopeAndStripsSecrets"/>.
    /// </summary>
    private sealed class StubExportService : ISettingsExportService
    {
        public Task<JsonObject> BuildExportAsync(CancellationToken ct = default)
        {
            var envelope = new JsonObject
            {
                ["schemaVersion"] = 1,
                ["exportedAt"]    = DateTimeOffset.UtcNow.ToString("o"),
                ["app"]           = "RumbleStreamCompanion",
                ["appVersion"]    = "0.15.2",
                ["sections"]      = new JsonObject
                {
                    ["RumbleApi"] = new JsonObject
                    {
                        // ApiKey intentionally absent — secrets stripped
                        ["BaseUrl"]        = "https://rumble.com",
                        ["TimeoutSeconds"] = 30,
                    },
                    ["Polling"] = new JsonObject
                    {
                        ["LiveIntervalSeconds"] = 15,
                    },
                },
            };
            return Task.FromResult(envelope);
        }
    }

    /// <summary>
    /// Minimal import service stub that delegates to the real implementation for
    /// preview/apply so endpoint routing + serialisation can be verified without
    /// spinning up a full store in the endpoint test harness.
    /// </summary>
    private sealed class StubImportService : ISettingsImportService
    {
        // Re-uses real implementation logic to keep test meaningful.
        // Inner service is constructed lazily so APPDATA is already set by
        // InitializeAsync when the first request arrives.
        private readonly SettingsImportService _inner;

        public StubImportService()
        {
            _inner = new SettingsImportService(
                new UserSettingsStore(NullLogger<UserSettingsStore>.Instance),
                new StubDefaults(),
                NullLogger<SettingsImportService>.Instance);
        }

        public ImportPreview Preview(JsonObject? payload)
            => _inner.Preview(payload);

        public Task<ImportApplyResult> ApplyAsync(
            JsonObject? payload,
            IReadOnlyList<string> selectedSections,
            CancellationToken ct = default)
            => _inner.ApplyAsync(payload, selectedSections, ct);
    }
}
