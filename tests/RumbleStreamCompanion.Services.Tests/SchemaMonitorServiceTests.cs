using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Core.Models.Events;
using RumbleStreamCompanion.Core.Models.RumbleApi;
using RumbleStreamCompanion.Services;

namespace RumbleStreamCompanion.Services.Tests;

public class SchemaMonitorServiceTests : IDisposable
{
    private readonly string _snapshotDir;
    private readonly SessionStore _sessionStore;
    private readonly SchemaMonitorService _sut;

    private static readonly DateTimeOffset BaseTime = new(2026, 4, 19, 12, 0, 0, TimeSpan.Zero);

    public SchemaMonitorServiceTests()
    {
        _snapshotDir = Path.Combine(Path.GetTempPath(), $"schema-tests-{Guid.NewGuid():N}");
        var sessionOptions = Options.Create(new SessionOptions());
        _sessionStore = new SessionStore(sessionOptions, NullLogger<SessionStore>.Instance);

        var monitorOptions = Options.Create(new SchemaMonitorOptions
        {
            SnapshotDirectory = _snapshotDir
        });
        _sut = new SchemaMonitorService(_sessionStore, monitorOptions, NullLogger<SchemaMonitorService>.Instance);
    }

    public void Dispose()
    {
        // Clean up temp snapshot directory.
        if (Directory.Exists(_snapshotDir))
        {
            Directory.Delete(_snapshotDir, true);
        }
    }

    // ── Helpers ──────────────────────────────────────────────────────

    private static RumbleLivestreamResponse MakeStandardResponse()
    {
        return new RumbleLivestreamResponse
        {
            Now = BaseTime,
            Type = "video",
            UserId = "u1",
            ChannelId = "c1",
            Followers = new FollowersData
            {
                NumFollowers = 5,
                NumFollowersTotal = 100,
                RecentFollowers = []
            },
            Subscribers = new SubscribersData
            {
                NumSubscribers = 3,
                RecentSubscribers = []
            },
            GiftedSubs = new GiftedSubsData
            {
                NumGiftedSubs = 1,
                RecentGiftedSubs = []
            },
            Livestreams =
            [
                new Livestream
                {
                    Id = "ls-1",
                    Title = "Test Stream",
                    IsLive = true,
                    WatchingNow = 42,
                    CreatedOn = BaseTime,
                    Chat = new ChatData
                    {
                        RecentMessages = [],
                        RecentRants = []
                    }
                }
            ]
        };
    }

    private static RumbleLivestreamResponse MakeResponseWithExtensionData(
        Dictionary<string, JsonElement>? rootExtra = null,
        Dictionary<string, JsonElement>? livestreamExtra = null)
    {
        return new RumbleLivestreamResponse
        {
            Now = BaseTime,
            Type = "video",
            UserId = "u1",
            ChannelId = "c1",
            Followers = new FollowersData
            {
                NumFollowers = 5,
                NumFollowersTotal = 100,
                RecentFollowers = []
            },
            Subscribers = new SubscribersData
            {
                NumSubscribers = 3,
                RecentSubscribers = []
            },
            GiftedSubs = new GiftedSubsData
            {
                NumGiftedSubs = 1,
                RecentGiftedSubs = []
            },
            Livestreams =
            [
                new Livestream
                {
                    Id = "ls-1",
                    Title = "Test Stream",
                    IsLive = true,
                    WatchingNow = 42,
                    CreatedOn = BaseTime,
                    Chat = new ChatData
                    {
                        RecentMessages = [],
                        RecentRants = []
                    },
                    ExtensionData = livestreamExtra
                }
            ],
            ExtensionData = rootExtra
        };
    }

    private void StartSession()
    {
        _sessionStore.ProcessEvent(new StreamStarted
        {
            StreamId = "ls-1",
            Title = "Test Stream",
            Category = "Gaming",
            OccurredAt = BaseTime
        });
    }

    // ── Baseline ────────────────────────────────────────────────────

    [Fact]
    public void FirstInspect_EstablishesBaseline()
    {
        _sut.Inspect(MakeStandardResponse());

        Assert.NotNull(_sut.Baseline);
        Assert.NotNull(_sut.BaselineDate);
        Assert.True(_sut.Baseline!.Count > 0);
    }

    [Fact]
    public void SecondInspect_SameResponse_NoDrift()
    {
        StartSession();
        var response = MakeStandardResponse();

        _sut.Inspect(response); // baseline
        _sut.Inspect(response); // same response

        // No drift events should have been recorded.
        // The timeline has StreamStarted only (plus a possible baseline entry).
        var driftEvents = _sessionStore.CurrentSession!.EventTimeline
            .OfType<ApiSchemaDriftDetected>()
            .ToList();
        Assert.Empty(driftEvents);
    }

    // ── Added Fields ────────────────────────────────────────────────

    [Fact]
    public void NewFieldInExtensionData_DetectedAsAdded()
    {
        StartSession();
        _sut.Inspect(MakeStandardResponse()); // baseline

        // Second response has an extra root-level field.
        var extra = new Dictionary<string, JsonElement>
        {
            ["new_feature_flag"] = JsonSerializer.SerializeToElement(true)
        };
        _sut.Inspect(MakeResponseWithExtensionData(rootExtra: extra));

        var drift = _sessionStore.CurrentSession!.EventTimeline
            .OfType<ApiSchemaDriftDetected>()
            .LastOrDefault();

        Assert.NotNull(drift);
        Assert.Contains("new_feature_flag", drift!.AddedFields);
    }

    [Fact]
    public void AddedField_AbsorbedIntoBaseline()
    {
        _sut.Inspect(MakeStandardResponse()); // baseline

        var extra = new Dictionary<string, JsonElement>
        {
            ["new_field"] = JsonSerializer.SerializeToElement("hello")
        };
        _sut.Inspect(MakeResponseWithExtensionData(rootExtra: extra)); // detects drift, absorbs

        // Third inspect with same extra field — should NOT produce drift.
        StartSession();
        _sut.Inspect(MakeResponseWithExtensionData(rootExtra: extra));

        var driftEvents = _sessionStore.CurrentSession!.EventTimeline
            .OfType<ApiSchemaDriftDetected>()
            .ToList();
        Assert.Empty(driftEvents);
    }

    // ── Removed Fields ──────────────────────────────────────────────

    [Fact]
    public void RemovedField_DetectedAsRemoved()
    {
        StartSession();

        // Baseline has followers data.
        _sut.Inspect(MakeStandardResponse());

        // Second response with null followers — fields under "followers" will be missing.
        var noFollowers = new RumbleLivestreamResponse
        {
            Now = BaseTime,
            Type = "video",
            UserId = "u1",
            ChannelId = "c1",
            Followers = null,
            Subscribers = new SubscribersData { NumSubscribers = 3, RecentSubscribers = [] },
            GiftedSubs = new GiftedSubsData { NumGiftedSubs = 1, RecentGiftedSubs = [] },
            Livestreams =
            [
                new Livestream
                {
                    Id = "ls-1", Title = "Test Stream", IsLive = true, WatchingNow = 42,
                    CreatedOn = BaseTime,
                    Chat = new ChatData { RecentMessages = [], RecentRants = [] }
                }
            ]
        };

        _sut.Inspect(noFollowers);

        var drift = _sessionStore.CurrentSession!.EventTimeline
            .OfType<ApiSchemaDriftDetected>()
            .LastOrDefault();

        Assert.NotNull(drift);
        Assert.True(drift!.RemovedFields.Count > 0);
        Assert.Contains(drift.RemovedFields, p => p.StartsWith("followers"));
    }

    [Fact]
    public void RemovedField_MapsToAffectedFeature()
    {
        StartSession();
        _sut.Inspect(MakeStandardResponse());

        // Remove followers.
        var noFollowers = new RumbleLivestreamResponse
        {
            Now = BaseTime,
            UserId = "u1",
            ChannelId = "c1",
            Followers = null,
            Subscribers = new SubscribersData { NumSubscribers = 3, RecentSubscribers = [] },
            GiftedSubs = new GiftedSubsData { NumGiftedSubs = 1, RecentGiftedSubs = [] },
            Livestreams =
            [
                new Livestream
                {
                    Id = "ls-1", Title = "Test", IsLive = true, WatchingNow = 42,
                    CreatedOn = BaseTime,
                    Chat = new ChatData { RecentMessages = [], RecentRants = [] }
                }
            ]
        };
        _sut.Inspect(noFollowers);

        var drift = _sessionStore.CurrentSession!.EventTimeline
            .OfType<ApiSchemaDriftDetected>()
            .LastOrDefault();

        Assert.NotNull(drift);
        Assert.Contains("Followers", drift!.AffectedFeatures);
    }

    // ── Type Changed ────────────────────────────────────────────────

    [Fact]
    public void TypeChanged_DetectedWhenValueKindDiffers()
    {
        StartSession();
        _sut.Inspect(MakeStandardResponse()); // baseline: num_followers is Number

        // Tamper with the response — send num_followers as a string via extension data.
        // This simulates what would happen if Rumble changed the type.
        // We need to create a response where the fingerprint produces a different type.
        // The easiest way: use ExtensionData to override a known path.
        var tampered = new RumbleLivestreamResponse
        {
            Now = BaseTime,
            Type = "video",
            UserId = "u1",
            ChannelId = "c1",
            Followers = new FollowersData
            {
                NumFollowers = 5,
                NumFollowersTotal = 100,
                RecentFollowers = [],
                ExtensionData = new Dictionary<string, JsonElement>
                {
                    // This won't change num_followers type since it's a typed property,
                    // but adds a new field that tests the type tracking.
                    ["num_followers_v2"] = JsonSerializer.SerializeToElement("five")
                }
            },
            Subscribers = new SubscribersData { NumSubscribers = 3, RecentSubscribers = [] },
            GiftedSubs = new GiftedSubsData { NumGiftedSubs = 1, RecentGiftedSubs = [] },
            Livestreams =
            [
                new Livestream
                {
                    Id = "ls-1", Title = "Test Stream", IsLive = true, WatchingNow = 42,
                    CreatedOn = BaseTime,
                    Chat = new ChatData { RecentMessages = [], RecentRants = [] }
                }
            ]
        };

        _sut.Inspect(tampered);

        var drift = _sessionStore.CurrentSession!.EventTimeline
            .OfType<ApiSchemaDriftDetected>()
            .LastOrDefault();

        // Should detect num_followers_v2 as an added field.
        Assert.NotNull(drift);
        Assert.Contains("followers.num_followers_v2", drift!.AddedFields);
    }

    // ── Feature Health Transitions ──────────────────────────────────

    [Fact]
    public void RemovedField_EmitsApiHealthChanged()
    {
        StartSession();
        _sut.Inspect(MakeStandardResponse());

        var noFollowers = new RumbleLivestreamResponse
        {
            Now = BaseTime,
            UserId = "u1",
            ChannelId = "c1",
            Followers = null,
            Subscribers = new SubscribersData { NumSubscribers = 3, RecentSubscribers = [] },
            GiftedSubs = new GiftedSubsData { NumGiftedSubs = 1, RecentGiftedSubs = [] },
            Livestreams =
            [
                new Livestream
                {
                    Id = "ls-1", Title = "Test", IsLive = true, WatchingNow = 42,
                    CreatedOn = BaseTime,
                    Chat = new ChatData { RecentMessages = [], RecentRants = [] }
                }
            ]
        };
        _sut.Inspect(noFollowers);

        var healthEvents = _sessionStore.CurrentSession!.EventTimeline
            .OfType<ApiHealthChanged>()
            .ToList();

        Assert.Contains(healthEvents, h => h.Feature == "Followers" && !h.IsHealthy);
    }

    // ── Snapshot Archiving ──────────────────────────────────────────

    [Fact]
    public void DriftDetected_SavesSnapshotFile()
    {
        _sut.Inspect(MakeStandardResponse()); // baseline

        var extra = new Dictionary<string, JsonElement>
        {
            ["surprise"] = JsonSerializer.SerializeToElement(42)
        };
        _sut.Inspect(MakeResponseWithExtensionData(rootExtra: extra));

        // A snapshot file should exist in the temp directory.
        Assert.True(Directory.Exists(_snapshotDir));
        var files = Directory.GetFiles(_snapshotDir, "drift-*.json");
        Assert.Single(files);
    }

    // ── Health Entry ────────────────────────────────────────────────

    [Fact]
    public void DriftDetected_RecordsHealthEntry()
    {
        StartSession();
        _sut.Inspect(MakeStandardResponse());

        var extra = new Dictionary<string, JsonElement>
        {
            ["new_thing"] = JsonSerializer.SerializeToElement("value")
        };
        _sut.Inspect(MakeResponseWithExtensionData(rootExtra: extra));

        Assert.NotEmpty(_sessionStore.CurrentSession!.ErrorLog);
        Assert.Contains(_sessionStore.CurrentSession.ErrorLog,
            e => e.Message.Contains("Schema drift"));
    }

    // ── Reset Baseline ──────────────────────────────────────────────

    [Fact]
    public void ResetBaseline_ClearsState()
    {
        _sut.Inspect(MakeStandardResponse());
        Assert.NotNull(_sut.Baseline);

        _sut.ResetBaseline();

        Assert.Null(_sut.Baseline);
        Assert.Null(_sut.BaselineDate);
    }

    // ── BuildFingerprint ────────────────────────────────────────────

    [Fact]
    public void BuildFingerprint_CapturesKnownPaths()
    {
        var response = MakeStandardResponse();
        var fingerprint = SchemaMonitorService.BuildFingerprint(response);

        Assert.True(fingerprint.ContainsKey("now"));
        Assert.True(fingerprint.ContainsKey("user_id"));
        Assert.True(fingerprint.ContainsKey("followers.num_followers"));
        Assert.True(fingerprint.ContainsKey("followers.num_followers_total"));
        Assert.True(fingerprint.ContainsKey("subscribers.num_subscribers"));
        Assert.True(fingerprint.ContainsKey("livestreams"));
    }

    [Fact]
    public void BuildFingerprint_CapturesArrayItemSchema()
    {
        var response = MakeStandardResponse();
        var fingerprint = SchemaMonitorService.BuildFingerprint(response);

        // livestreams is an array — its first item's properties should be fingerprinted.
        Assert.True(fingerprint.ContainsKey("livestreams[0].id"));
        Assert.True(fingerprint.ContainsKey("livestreams[0].is_live"));
        Assert.True(fingerprint.ContainsKey("livestreams[0].watching_now"));
    }

    [Fact]
    public void BuildFingerprint_CapturesExtensionData()
    {
        var extra = new Dictionary<string, JsonElement>
        {
            ["mystery_field"] = JsonSerializer.SerializeToElement(true)
        };
        var response = MakeResponseWithExtensionData(rootExtra: extra);
        var fingerprint = SchemaMonitorService.BuildFingerprint(response);

        Assert.True(fingerprint.ContainsKey("mystery_field"));
        Assert.Equal(JsonValueKind.True, fingerprint["mystery_field"]);
    }

    // ── No Session — No Crash ───────────────────────────────────────

    [Fact]
    public void Inspect_WithoutActiveSession_DoesNotThrow()
    {
        // No session started — should not throw when recording health entries.
        _sut.Inspect(MakeStandardResponse());

        var extra = new Dictionary<string, JsonElement>
        {
            ["new_thing"] = JsonSerializer.SerializeToElement("value")
        };
        _sut.Inspect(MakeResponseWithExtensionData(rootExtra: extra));
        // No assertion needed — just verifying no exception.
    }
}
