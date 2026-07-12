using System.Threading.Channels;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Core.Interfaces;
using RumbleStreamCompanion.Core.Models.Events;
using RumbleStreamCompanion.Core.Models.RumbleApi;
using RumbleStreamCompanion.Core.Results;
using RumbleStreamCompanion.Services;
using RumbleStreamCompanion.Services.Polling;

namespace RumbleStreamCompanion.Services.Tests;

public class RumblePollingServiceTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 4, 19, 12, 0, 0, TimeSpan.Zero);

    private static RumbleLivestreamResponse MakeLiveResponse(int watchingNow = 10)
    {
        return new RumbleLivestreamResponse
        {
            Now = BaseTime,
            Type = "video",
            UserId = "u1",
            ChannelId = "c1",
            Followers = new FollowersData
            {
                NumFollowers = 0,
                NumFollowersTotal = 100,
                RecentFollowers = [new Follower { Username = "alice", FollowedOn = BaseTime }]
            },
            Subscribers = new SubscribersData { NumSubscribers = 0, RecentSubscribers = [] },
            GiftedSubs = new GiftedSubsData { NumGiftedSubs = 0, RecentGiftedSubs = [] },
            Livestreams =
            [
                new Livestream
                {
                    Id = "ls-1",
                    Title = "Test Stream",
                    IsLive = true,
                    WatchingNow = watchingNow,
                    CreatedOn = BaseTime,
                    Chat = new ChatData { RecentMessages = [], RecentRants = [] }
                }
            ]
        };
    }

    private static RumbleLivestreamResponse MakeOfflineResponse()
    {
        return new RumbleLivestreamResponse
        {
            Now = BaseTime,
            Type = "video",
            UserId = "u1",
            ChannelId = "c1",
            Followers = new FollowersData { NumFollowers = 0, NumFollowersTotal = 100, RecentFollowers = [] },
            Subscribers = new SubscribersData { NumSubscribers = 0, RecentSubscribers = [] },
            GiftedSubs = new GiftedSubsData { NumGiftedSubs = 0, RecentGiftedSubs = [] },
            Livestreams = []
        };
    }

    private static (RumblePollingService Service, StubApiClient ApiClient, ChannelReader<StreamEvent> Reader, SessionStore Store) CreateService(
        int liveInterval = 4,
        int offlineInterval = 15,
        int sampleEveryNth = 8)
    {
        var apiClient = new StubApiClient();
        var diffService = new EventDiffService(NullLogger<EventDiffService>.Instance);
        var sessionOptions = Options.Create(new SessionOptions());
        var sessionStore = new SessionStore(sessionOptions, NullLogger<SessionStore>.Instance);
        var schemaMonitorOptions = Options.Create(new SchemaMonitorOptions
        {
            SnapshotDirectory = Path.Combine(Path.GetTempPath(), $"polling-tests-{Guid.NewGuid():N}")
        });
        var schemaMonitor = new SchemaMonitorService(sessionStore, schemaMonitorOptions, NullLogger<SchemaMonitorService>.Instance);
        var pollTracker = new PollHealthTracker(TimeProvider.System, NullLogger<PollHealthTracker>.Instance);

        var channel = Channel.CreateUnbounded<StreamEvent>(new UnboundedChannelOptions
        {
            SingleWriter = true,
            SingleReader = true
        });

        var pollingOptions = Options.Create(new PollingOptions
        {
            LiveIntervalSeconds = liveInterval,
            OfflineIntervalSeconds = offlineInterval,
            ViewerSampleEveryNthPoll = sampleEveryNth
        });

        var rumbleMonitor = Substitute.For<IOptionsMonitor<RumbleApiOptions>>();
        rumbleMonitor.CurrentValue.Returns(new RumbleApiOptions { ApiKey = "test-key" });

        var service = new RumblePollingService(
            apiClient,
            diffService,
            schemaMonitor,
            sessionStore,
            pollTracker,
            channel.Writer,
            pollingOptions,
            rumbleMonitor,
            NullLogger<RumblePollingService>.Instance);

        return (service, apiClient, channel.Reader, sessionStore);
    }

    // ── Success Scenarios ───────────────────────────────────────────

    [Fact]
    public async Task PollOnce_Success_WritesEventsToChannel()
    {
        var (service, apiClient, reader, _) = CreateService();
        apiClient.NextResult = new RumbleApiResult.Success(MakeLiveResponse(), 50, BaseTime);

        await service.PollOnceAsync(CancellationToken.None);

        // Should have at least one event written (FollowerAdded from alice).
        Assert.True(reader.TryRead(out var ev));
        Assert.IsType<FollowerAdded>(ev);
    }

    [Fact]
    public async Task PollOnce_Success_ReturnsLiveInterval()
    {
        var (service, apiClient, _, _) = CreateService(liveInterval: 4);
        apiClient.NextResult = new RumbleApiResult.Success(MakeLiveResponse(), 50, BaseTime);

        var delay = await service.PollOnceAsync(CancellationToken.None);

        Assert.Equal(TimeSpan.FromSeconds(4), delay);
    }

    [Fact]
    public async Task PollOnce_OfflineResponse_ReturnsOfflineInterval()
    {
        var (service, apiClient, _, _) = CreateService(offlineInterval: 15);
        apiClient.NextResult = new RumbleApiResult.Success(MakeOfflineResponse(), 50, BaseTime);

        var delay = await service.PollOnceAsync(CancellationToken.None);

        Assert.Equal(TimeSpan.FromSeconds(15), delay);
    }

    [Fact]
    public async Task PollOnce_Success_UpdatesSessionStore()
    {
        var (service, apiClient, _, store) = CreateService();

        // First poll — offline to establish baseline.
        apiClient.NextResult = new RumbleApiResult.Success(MakeOfflineResponse(), 50, BaseTime);
        await service.PollOnceAsync(CancellationToken.None);

        // Second poll — go live (triggers StreamStarted).
        apiClient.NextResult = new RumbleApiResult.Success(MakeLiveResponse(), 50, BaseTime);
        await service.PollOnceAsync(CancellationToken.None);

        Assert.True(store.HasActiveSession);
    }

    // ── Rate Limit ──────────────────────────────────────────────────

    [Fact]
    public async Task PollOnce_RateLimited_ReturnsRetryAfterDelay()
    {
        var (service, apiClient, _, _) = CreateService();
        apiClient.NextResult = new RumbleApiResult.RateLimited(60, BaseTime);

        var delay = await service.PollOnceAsync(CancellationToken.None);

        Assert.Equal(TimeSpan.FromSeconds(60), delay);
    }

    [Fact]
    public async Task PollOnce_RateLimitedNoHeader_DefaultsTo30s()
    {
        var (service, apiClient, _, _) = CreateService();
        apiClient.NextResult = new RumbleApiResult.RateLimited(null, BaseTime);

        var delay = await service.PollOnceAsync(CancellationToken.None);

        Assert.Equal(TimeSpan.FromSeconds(30), delay);
    }

    [Fact]
    public async Task PollOnce_RateLimited_RecordsHealthEntry()
    {
        var (service, apiClient, _, store) = CreateService();

        // Start a session first so health entries are recorded.
        apiClient.NextResult = new RumbleApiResult.Success(MakeOfflineResponse(), 50, BaseTime);
        await service.PollOnceAsync(CancellationToken.None);
        apiClient.NextResult = new RumbleApiResult.Success(MakeLiveResponse(), 50, BaseTime);
        await service.PollOnceAsync(CancellationToken.None);

        // Now hit rate limit.
        apiClient.NextResult = new RumbleApiResult.RateLimited(30, BaseTime);
        await service.PollOnceAsync(CancellationToken.None);

        Assert.NotEmpty(store.CurrentSession!.ErrorLog);
        Assert.Contains(store.CurrentSession.ErrorLog,
            e => e.Message.Contains("rate limit", StringComparison.OrdinalIgnoreCase));
    }

    // ── Network Error ───────────────────────────────────────────────

    [Fact]
    public async Task PollOnce_NetworkError_ReturnsDoubledInterval()
    {
        var (service, apiClient, _, _) = CreateService(offlineInterval: 15);
        apiClient.NextResult = new RumbleApiResult.NetworkError("DNS failed", BaseTime);

        var delay = await service.PollOnceAsync(CancellationToken.None);

        // Offline interval × 2 = 30s (not yet live, so offline interval applies).
        Assert.Equal(TimeSpan.FromSeconds(30), delay);
    }

    [Fact]
    public async Task PollOnce_NetworkError_RecordsHealthEntry()
    {
        var (service, apiClient, _, store) = CreateService();

        // Start a session.
        apiClient.NextResult = new RumbleApiResult.Success(MakeOfflineResponse(), 50, BaseTime);
        await service.PollOnceAsync(CancellationToken.None);
        apiClient.NextResult = new RumbleApiResult.Success(MakeLiveResponse(), 50, BaseTime);
        await service.PollOnceAsync(CancellationToken.None);

        apiClient.NextResult = new RumbleApiResult.NetworkError("Connection refused", BaseTime);
        await service.PollOnceAsync(CancellationToken.None);

        Assert.Contains(store.CurrentSession!.ErrorLog,
            e => e.Message.Contains("Connection refused"));
    }

    // ── HTTP Error ──────────────────────────────────────────────────

    [Fact]
    public async Task PollOnce_HttpError_ReturnsDoubledInterval()
    {
        var (service, apiClient, _, _) = CreateService(offlineInterval: 15);
        apiClient.NextResult = new RumbleApiResult.HttpError(500, "Internal Server Error", BaseTime);

        var delay = await service.PollOnceAsync(CancellationToken.None);

        Assert.Equal(TimeSpan.FromSeconds(30), delay);
    }

    // ── Parse Error ─────────────────────────────────────────────────

    [Fact]
    public async Task PollOnce_ParseError_ReturnsNormalInterval()
    {
        var (service, apiClient, _, _) = CreateService(offlineInterval: 15);
        apiClient.NextResult = new RumbleApiResult.ParseError("Bad JSON", "{}", BaseTime);

        var delay = await service.PollOnceAsync(CancellationToken.None);

        // Parse errors don't double — just retry at normal interval.
        Assert.Equal(TimeSpan.FromSeconds(15), delay);
    }

    // ── Viewer Sampling ─────────────────────────────────────────────

    [Fact]
    public async Task ViewerSampling_RecordedEveryNthPoll()
    {
        var (service, apiClient, _, store) = CreateService(sampleEveryNth: 3);

        // Start session: offline → live.
        apiClient.NextResult = new RumbleApiResult.Success(MakeOfflineResponse(), 50, BaseTime);
        await service.PollOnceAsync(CancellationToken.None);
        apiClient.NextResult = new RumbleApiResult.Success(MakeLiveResponse(watchingNow: 42), 50, BaseTime);
        await service.PollOnceAsync(CancellationToken.None);

        // Now do 3 more live polls — sample should be taken on the 3rd.
        for (var i = 0; i < 3; i++)
        {
            apiClient.NextResult = new RumbleApiResult.Success(MakeLiveResponse(watchingNow: 100 + i), 50, BaseTime);
            await service.PollOnceAsync(CancellationToken.None);
        }

        // At least one viewer sample should exist.
        Assert.NotEmpty(store.CurrentSession!.ViewerSamples);
    }

    // ── Milestone Flow ──────────────────────────────────────────────

    [Fact]
    public async Task Milestones_FlushedAndWrittenToChannel()
    {
        // Use small milestone interval for testing.
        var apiClient = new StubApiClient();
        var diffService = new EventDiffService(NullLogger<EventDiffService>.Instance);
        var sessionOptions = Options.Create(new SessionOptions
        {
            MilestoneFollowerInterval = 2 // Emit every 2 followers.
        });
        var sessionStore = new SessionStore(sessionOptions, NullLogger<SessionStore>.Instance);

        var channel = Channel.CreateUnbounded<StreamEvent>();
        var pollingOptions = Options.Create(new PollingOptions());
        var schemaMonitorOptions = Options.Create(new SchemaMonitorOptions
        {
            SnapshotDirectory = Path.Combine(Path.GetTempPath(), $"polling-tests-{Guid.NewGuid():N}")
        });
        var schemaMonitor = new SchemaMonitorService(sessionStore, schemaMonitorOptions, NullLogger<SchemaMonitorService>.Instance);
        var pollTracker = new PollHealthTracker(TimeProvider.System, NullLogger<PollHealthTracker>.Instance);

        var rumbleMonitor = Substitute.For<IOptionsMonitor<RumbleApiOptions>>();
        rumbleMonitor.CurrentValue.Returns(new RumbleApiOptions { ApiKey = "test-key" });

        var service = new RumblePollingService(
            apiClient, diffService, schemaMonitor, sessionStore, pollTracker, channel.Writer,
            pollingOptions, rumbleMonitor, NullLogger<RumblePollingService>.Instance);

        // First poll offline to seed.
        apiClient.NextResult = new RumbleApiResult.Success(MakeOfflineResponse(), 50, BaseTime);
        await service.PollOnceAsync(CancellationToken.None);

        // Go live with 2 followers — should trigger StreamStarted + 2 FollowerAdded + milestone.
        var liveResponse = new RumbleLivestreamResponse
        {
            Now = BaseTime,
            UserId = "u1",
            ChannelId = "c1",
            Followers = new FollowersData
            {
                NumFollowers = 2,
                NumFollowersTotal = 100,
                RecentFollowers =
                [
                    new Follower { Username = "f1", FollowedOn = BaseTime.AddSeconds(1) },
                    new Follower { Username = "f2", FollowedOn = BaseTime.AddSeconds(2) }
                ]
            },
            Subscribers = new SubscribersData { NumSubscribers = 0, RecentSubscribers = [] },
            GiftedSubs = new GiftedSubsData { NumGiftedSubs = 0, RecentGiftedSubs = [] },
            Livestreams =
            [
                new Livestream
                {
                    Id = "ls-1", Title = "Test", IsLive = true, WatchingNow = 10, CreatedOn = BaseTime,
                    Chat = new ChatData { RecentMessages = [], RecentRants = [] }
                }
            ]
        };

        apiClient.NextResult = new RumbleApiResult.Success(liveResponse, 50, BaseTime);
        await service.PollOnceAsync(CancellationToken.None);

        // Drain the channel and check for a MilestoneReached event.
        var events = new List<StreamEvent>();
        while (channel.Reader.TryRead(out var ev))
        {
            events.Add(ev);
        }

        Assert.Contains(events, e => e is MilestoneReached { MilestoneType: "Followers", Threshold: 2 });
    }

    // ── Test Double ─────────────────────────────────────────────────

    public class StubApiClient : IRumbleApiClient
    {
        public RumbleApiResult NextResult { get; set; } =
            new RumbleApiResult.Success(
                new RumbleLivestreamResponse
                {
                    Now = BaseTime,
                    Livestreams = []
                }, 0, BaseTime);

        public Task<RumbleApiResult> PollAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult(NextResult);
        }
    }
}
