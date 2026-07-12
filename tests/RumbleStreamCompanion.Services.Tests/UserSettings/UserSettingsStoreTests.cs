using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using RumbleStreamCompanion.Services.UserSettings;
using Xunit;

namespace RumbleStreamCompanion.Services.Tests.UserSettings;

[Collection("AppDataSerial")]
public class UserSettingsStoreTests : IDisposable
{
    private readonly string _tempDir;
    private readonly UserSettingsStore _store;

    public UserSettingsStoreTests()
    {
        // Override APPDATA so tests don't touch the real user profile.
        _tempDir = Path.Combine(Path.GetTempPath(), "rsc_tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        Environment.SetEnvironmentVariable("APPDATA", _tempDir);

        _store = new UserSettingsStore(NullLogger<UserSettingsStore>.Instance);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { /* best effort */ }
    }

    [Fact]
    public void FilePath_IsUnderAppDataRumbleStreamCompanion()
    {
        _store.FilePath.Should().StartWith(_tempDir);
        _store.FilePath.Should().EndWith("user-settings.json");
        _store.FilePath.Should().Contain("RumbleStreamCompanion");
    }

    [Fact]
    public async Task LoadAsync_ReturnsEmptyObject_WhenFileMissing()
    {
        var result = await _store.LoadAsync();
        result.Should().NotBeNull();
        result.Count.Should().Be(0);
    }

    [Fact]
    public async Task SaveAsync_CreatesFileWithPatchContent()
    {
        var patch = new JsonObject
        {
            ["Rumble"] = new JsonObject
            {
                ["ApiKey"] = "secret-123",
                ["PollIntervalSeconds"] = 30,
            }
        };

        await _store.SaveAsync(patch);

        File.Exists(_store.FilePath).Should().BeTrue();

        var reloaded = await _store.LoadAsync();
        reloaded["Rumble"]!["ApiKey"]!.GetValue<string>().Should().Be("secret-123");
        reloaded["Rumble"]!["PollIntervalSeconds"]!.GetValue<int>().Should().Be(30);
    }

    [Fact]
    public async Task SaveAsync_MergesFieldByField_PreservesExistingValues()
    {
        // First save — full Rumble section.
        await _store.SaveAsync(new JsonObject
        {
            ["Rumble"] = new JsonObject
            {
                ["ApiKey"] = "original-key",
                ["PollIntervalSeconds"] = 15,
            }
        });

        // Second save — patch only the poll interval.
        await _store.SaveAsync(new JsonObject
        {
            ["Rumble"] = new JsonObject
            {
                ["PollIntervalSeconds"] = 60,
            }
        });

        var reloaded = await _store.LoadAsync();
        reloaded["Rumble"]!["ApiKey"]!.GetValue<string>().Should().Be("original-key");
        reloaded["Rumble"]!["PollIntervalSeconds"]!.GetValue<int>().Should().Be(60);
    }

    [Fact]
    public async Task SaveAsync_MergesNestedObjects()
    {
        await _store.SaveAsync(new JsonObject
        {
            ["Obs"] = new JsonObject
            {
                ["Host"] = "localhost",
                ["Port"] = 4455,
                ["Nested"] = new JsonObject { ["Deep"] = "a" },
            }
        });

        await _store.SaveAsync(new JsonObject
        {
            ["Obs"] = new JsonObject
            {
                ["Nested"] = new JsonObject { ["Deep"] = "b" },
            }
        });

        var reloaded = await _store.LoadAsync();
        reloaded["Obs"]!["Host"]!.GetValue<string>().Should().Be("localhost");
        reloaded["Obs"]!["Port"]!.GetValue<int>().Should().Be(4455);
        reloaded["Obs"]!["Nested"]!["Deep"]!.GetValue<string>().Should().Be("b");
    }

    [Fact]
    public async Task ReplaceAsync_DiscardsExistingContent()
    {
        await _store.SaveAsync(new JsonObject
        {
            ["Rumble"] = new JsonObject { ["ApiKey"] = "keep-or-not" }
        });

        await _store.ReplaceAsync(new JsonObject());

        var reloaded = await _store.LoadAsync();
        reloaded.Count.Should().Be(0);
    }

    [Fact]
    public void MergeWithDefaults_UserValuesTakePrecedence()
    {
        var defaults = new JsonObject
        {
            ["Rumble"] = new JsonObject
            {
                ["ApiKey"] = "",
                ["PollIntervalSeconds"] = 15,
                ["BaseUrl"] = "https://rumble.com",
            }
        };
        var user = new JsonObject
        {
            ["Rumble"] = new JsonObject
            {
                ["ApiKey"] = "user-key",
            }
        };

        var merged = _store.MergeWithDefaults(defaults, user);

        merged["Rumble"]!["ApiKey"]!.GetValue<string>().Should().Be("user-key");
        merged["Rumble"]!["PollIntervalSeconds"]!.GetValue<int>().Should().Be(15);
        merged["Rumble"]!["BaseUrl"]!.GetValue<string>().Should().Be("https://rumble.com");
    }

    [Fact]
    public void MergeWithDefaults_DoesNotMutateOriginalDefaults()
    {
        var defaults = new JsonObject
        {
            ["Rumble"] = new JsonObject { ["ApiKey"] = "default" }
        };
        var user = new JsonObject
        {
            ["Rumble"] = new JsonObject { ["ApiKey"] = "user" }
        };

        _store.MergeWithDefaults(defaults, user);

        defaults["Rumble"]!["ApiKey"]!.GetValue<string>().Should().Be("default");
    }

    [Fact]
    public async Task LoadAsync_ReturnsEmpty_WhenFileIsCorrupt()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_store.FilePath)!);
        await File.WriteAllTextAsync(_store.FilePath, "{ this is: not json");

        var result = await _store.LoadAsync();
        result.Count.Should().Be(0);
    }
}
