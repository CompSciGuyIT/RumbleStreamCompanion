using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Core.Models.Diagnostics;
using RumbleStreamCompanion.Core.Models.Events;
using RumbleStreamCompanion.Core.Models.Session;
using RumbleStreamCompanion.Services;

namespace RumbleStreamCompanion.Services.Tests;

public class SessionStoreTests
{
    private readonly SessionStore _sut;

    private static readonly DateTimeOffset BaseTime = new(2026, 4, 19, 12, 0, 0, TimeSpan.Zero);

    public SessionStoreTests()
    {
        var options = Options.Create(new SessionOptions
        {
            MaxChatRetained = 2000,
            MaxErrorLogEntries = 200,
            MilestoneFollowerInterval = 50,
            MilestoneSubscriberInterval = 10
        });
        _sut = new SessionStore(options, NullLogger<SessionStore>.Instance);
    }

    private static SessionStore CreateStoreWithOptions(
        int milestoneFollowerInterval = 50,
        int milestoneSubscriberInterval = 10,
        int maxChat = 2000,
        int maxErrorLog = 200)
    {
        var options = Options.Create(new SessionOptions
        {
            MaxChatRetained = maxChat,
            MaxErrorLogEntries = maxErrorLog,
            MilestoneFollowerInterval = milestoneFollowerInterval,
            MilestoneSubscriberInterval = milestoneSubscriberInterval
        });
        return new SessionStore(options, NullLogger<SessionStore>.Instance);
    }

    // ── Helpers ──────────────────────────────────────────────────────

    private static StreamStarted MakeStreamStarted(string id = "ls-1", string title = "Test Stream")
    {
        return new StreamStarted
        {
            StreamId = id,
            Title = title,
            Category = "Gaming",
            OccurredAt = BaseTime
        };
    }

    private static StreamEnded MakeStreamEnded(string id = "ls-1")
    {
        return new StreamEnded
        {
            StreamId = id,
            Duration = TimeSpan.FromMinutes(60),
            OccurredAt = BaseTime.AddHours(1)
        };
    }

    private static FollowerAdded MakeFollower(string username = "alice", int secondsOffset = 0)
    {
        return new FollowerAdded
        {
            Username = username,
            FollowedOn = BaseTime.AddSeconds(secondsOffset)
        };
    }

    private static SubscriberAdded MakeSubscriber(string username = "bob", int amountCents = 500, decimal amountDollars = 5m, int secondsOffset = 0)
    {
        return new SubscriberAdded
        {
            Username = username,
            AmountCents = amountCents,
            AmountDollars = amountDollars,
            SubscribedOn = BaseTime.AddSeconds(secondsOffset)
        };
    }

    private static RantReceived MakeRant(string username = "charlie", int amountCents = 1000, decimal amountDollars = 10m)
    {
        return new RantReceived
        {
            Username = username,
            AmountCents = amountCents,
            AmountDollars = amountDollars,
            Message = "Great stream!",
            OccurredAt = BaseTime
        };
    }

    private static ChatMessageReceived MakeChat(string username = "dave", string text = "Hello")
    {
        return new ChatMessageReceived
        {
            Username = username,
            Text = text,
            OccurredAt = BaseTime
        };
    }

    private static ViewerCountChanged MakeViewerChange(int previous = 10, int current = 20)
    {
        return new ViewerCountChanged
        {
            Previous = previous,
            Current = current,
            OccurredAt = BaseTime
        };
    }

    // ── Session Lifecycle ───────────────────────────────────────────

    [Fact]
    public void Initially_NoActiveSession()
    {
        Assert.Null(_sut.CurrentSession);
        Assert.False(_sut.HasActiveSession);
    }

    [Fact]
    public void StreamStarted_CreatesActiveSession()
    {
        _sut.ProcessEvent(MakeStreamStarted());

        Assert.NotNull(_sut.CurrentSession);
        Assert.True(_sut.HasActiveSession);
        Assert.Equal("ls-1", _sut.CurrentSession!.StreamId);
        Assert.Equal("Test Stream", _sut.CurrentSession.Title);
        Assert.Equal("Gaming", _sut.CurrentSession.Category);
        Assert.Equal(BaseTime, _sut.CurrentSession.StartedAt);
        Assert.Null(_sut.CurrentSession.EndedAt);
    }

    [Fact]
    public void StreamStarted_GeneratesUniqueSessionId()
    {
        _sut.ProcessEvent(MakeStreamStarted());
        Assert.NotNull(_sut.CurrentSession);
        Assert.False(string.IsNullOrWhiteSpace(_sut.CurrentSession!.SessionId));
    }

    [Fact]
    public void StreamEnded_ClosesSession()
    {
        _sut.ProcessEvent(MakeStreamStarted());
        _sut.ProcessEvent(MakeStreamEnded());

        Assert.NotNull(_sut.CurrentSession);
        Assert.False(_sut.HasActiveSession);
        Assert.NotNull(_sut.CurrentSession!.EndedAt);
    }

    [Fact]
    public void EventWithoutSession_DoesNotThrow()
    {
        // Events before StreamStarted should be silently ignored.
        _sut.ProcessEvent(MakeFollower());
        Assert.Null(_sut.CurrentSession);
    }

    // ── Follower Counting ───────────────────────────────────────────

    [Fact]
    public void FollowerAdded_IncrementsCounter()
    {
        _sut.ProcessEvent(MakeStreamStarted());
        _sut.ProcessEvent(MakeFollower("alice"));
        _sut.ProcessEvent(MakeFollower("bob", 1));

        Assert.Equal(2, _sut.CurrentSession!.FollowersGained);
    }

    [Fact]
    public void FollowerAdded_AppearsInTimeline()
    {
        _sut.ProcessEvent(MakeStreamStarted());
        _sut.ProcessEvent(MakeFollower("alice"));

        // Timeline has StreamStarted + FollowerAdded.
        Assert.Equal(2, _sut.CurrentSession!.EventTimeline.Count);
        Assert.IsType<FollowerAdded>(_sut.CurrentSession.EventTimeline[1]);
    }

    // ── Subscriber Counting ─────────────────────────────────────────

    [Fact]
    public void SubscriberAdded_IncrementsCounter()
    {
        _sut.ProcessEvent(MakeStreamStarted());
        _sut.ProcessEvent(MakeSubscriber());

        Assert.Equal(1, _sut.CurrentSession!.SubscribersGained);
    }

    // ── Gifted Sub Counting ─────────────────────────────────────────

    [Fact]
    public void GiftedSubReceived_IncrementsCounter()
    {
        _sut.ProcessEvent(MakeStreamStarted());
        _sut.ProcessEvent(new GiftedSubReceived
        {
            PurchasedBy = "donor",
            TotalGifts = 5,
            RemainingGifts = 3,
            VideoId = 100,
            OccurredAt = BaseTime
        });

        Assert.Equal(1, _sut.CurrentSession!.GiftedSubsCount);
    }

    // ── Rant Tracking ───────────────────────────────────────────────

    [Fact]
    public void RantReceived_UpdatesCountAndTotal()
    {
        _sut.ProcessEvent(MakeStreamStarted());
        _sut.ProcessEvent(MakeRant(amountCents: 500, amountDollars: 5m));
        _sut.ProcessEvent(MakeRant(username: "eve", amountCents: 1500, amountDollars: 15m));

        Assert.Equal(2, _sut.CurrentSession!.RantCount);
        Assert.Equal(20m, _sut.CurrentSession.TotalRantDollars);
    }

    // ── Chat Message Tracking ───────────────────────────────────────

    [Fact]
    public void ChatMessage_AddedToChatList_NotToTimeline()
    {
        _sut.ProcessEvent(MakeStreamStarted());
        _sut.ProcessEvent(MakeChat());

        Assert.Single(_sut.CurrentSession!.ChatMessages);
        // Timeline should have only StreamStarted — chat is excluded from the timeline.
        Assert.Single(_sut.CurrentSession.EventTimeline);
        Assert.IsType<StreamStarted>(_sut.CurrentSession.EventTimeline[0]);
    }

    [Fact]
    public void ChatMessage_EnforcesCap()
    {
        var store = CreateStoreWithOptions(maxChat: 5);
        store.ProcessEvent(MakeStreamStarted());

        for (var i = 0; i < 8; i++)
        {
            store.ProcessEvent(MakeChat($"user{i}", $"msg{i}"));
        }

        Assert.Equal(5, store.CurrentSession!.ChatMessages.Count);
        // Oldest should be evicted — "user3" is the first retained.
        Assert.Equal("user3", store.CurrentSession.ChatMessages[0].Username);
    }

    // ── Viewer Count / Peak ─────────────────────────────────────────

    [Fact]
    public void ViewerCountChanged_UpdatesPeakViewers()
    {
        _sut.ProcessEvent(MakeStreamStarted());
        _sut.ProcessEvent(MakeViewerChange(0, 50));
        _sut.ProcessEvent(MakeViewerChange(50, 30));
        _sut.ProcessEvent(MakeViewerChange(30, 75));

        Assert.Equal(75, _sut.CurrentSession!.PeakViewers);
    }

    [Fact]
    public void ViewerCountChanged_AppearsInTimeline()
    {
        _sut.ProcessEvent(MakeStreamStarted());
        _sut.ProcessEvent(MakeViewerChange(0, 50));

        Assert.Equal(2, _sut.CurrentSession!.EventTimeline.Count);
        Assert.IsType<ViewerCountChanged>(_sut.CurrentSession.EventTimeline[1]);
    }

    // ── Viewer Sampling ─────────────────────────────────────────────

    [Fact]
    public void AddViewerSample_RecordsSample()
    {
        _sut.ProcessEvent(MakeStreamStarted());
        _sut.AddViewerSample(42);

        Assert.Single(_sut.CurrentSession!.ViewerSamples);
        Assert.Equal(42, _sut.CurrentSession.ViewerSamples[0].Value);
    }

    [Fact]
    public void AddViewerSample_WithoutSession_DoesNotThrow()
    {
        _sut.AddViewerSample(42);
        Assert.Null(_sut.CurrentSession);
    }

    // ── Error Log ───────────────────────────────────────────────────

    [Fact]
    public void AddHealthEntry_RecordsInErrorLog()
    {
        _sut.ProcessEvent(MakeStreamStarted());
        _sut.AddHealthEntry(new ApiHealthEntry
        {
            Timestamp = BaseTime,
            Severity = DiagnosticSeverity.Warning,
            Category = DiagnosticCategory.Network,
            Message = "Request timed out"
        });

        Assert.Single(_sut.CurrentSession!.ErrorLog);
        Assert.Equal("Request timed out", _sut.CurrentSession.ErrorLog[0].Message);
    }

    [Fact]
    public void AddHealthEntry_EnforcesCap()
    {
        var store = CreateStoreWithOptions(maxErrorLog: 5);
        store.ProcessEvent(MakeStreamStarted());

        for (var i = 0; i < 8; i++)
        {
            store.AddHealthEntry(new ApiHealthEntry
            {
                Timestamp = BaseTime.AddSeconds(i),
                Severity = DiagnosticSeverity.Warning,
                Category = DiagnosticCategory.Network,
                Message = $"Error {i}"
            });
        }

        Assert.Equal(5, store.CurrentSession!.ErrorLog.Count);
        // Oldest should be evicted — "Error 3" is the first retained.
        Assert.Equal("Error 3", store.CurrentSession.ErrorLog[0].Message);
    }

    [Fact]
    public void AddHealthEntry_WithoutSession_DoesNotThrow()
    {
        _sut.AddHealthEntry(new ApiHealthEntry
        {
            Timestamp = BaseTime,
            Severity = DiagnosticSeverity.Error,
            Category = DiagnosticCategory.Parse,
            Message = "Parse failure"
        });
        Assert.Null(_sut.CurrentSession);
    }

    // ── SessionStats ────────────────────────────────────────────────

    [Fact]
    public void GetCurrentStats_WithNoSession_ReturnsNull()
    {
        Assert.Null(_sut.GetCurrentStats());
    }

    [Fact]
    public void GetCurrentStats_ReturnsAccurateSummary()
    {
        _sut.ProcessEvent(MakeStreamStarted());
        _sut.ProcessEvent(MakeFollower("a", 1));
        _sut.ProcessEvent(MakeFollower("b", 2));
        _sut.ProcessEvent(MakeSubscriber("c", 500, 5m, 3));
        _sut.ProcessEvent(MakeRant("d", 2000, 20m));
        _sut.ProcessEvent(MakeViewerChange(0, 100));
        _sut.AddViewerSample(80);
        _sut.AddViewerSample(120);

        var stats = _sut.GetCurrentStats();

        Assert.NotNull(stats);
        Assert.Equal(2, stats!.FollowersGained);
        Assert.Equal(1, stats.SubscribersGained);
        Assert.Equal(20m, stats.TotalRantDollars);
        Assert.Equal(1, stats.RantCount);
        Assert.Equal(100, stats.PeakViewers);
        Assert.Equal(100.0, stats.AverageViewers); // (80 + 120) / 2
    }

    // ── Milestones ──────────────────────────────────────────────────

    [Fact]
    public void FollowerMilestone_EmitsAt50()
    {
        _sut.ProcessEvent(MakeStreamStarted());

        for (var i = 0; i < 50; i++)
        {
            _sut.ProcessEvent(MakeFollower($"user{i}", i));
        }

        var milestones = _sut.FlushPendingMilestones();
        Assert.Single(milestones);
        Assert.Equal("Followers", milestones[0].MilestoneType);
        Assert.Equal(50, milestones[0].Threshold);
    }

    [Fact]
    public void SubscriberMilestone_EmitsAt10()
    {
        _sut.ProcessEvent(MakeStreamStarted());

        for (var i = 0; i < 10; i++)
        {
            _sut.ProcessEvent(MakeSubscriber($"sub{i}", secondsOffset: i));
        }

        var milestones = _sut.FlushPendingMilestones();
        Assert.Single(milestones);
        Assert.Equal("Subscribers", milestones[0].MilestoneType);
        Assert.Equal(10, milestones[0].Threshold);
    }

    [Fact]
    public void Milestones_EmitMultipleWhenJumpingPastThresholds()
    {
        // With interval = 5, gaining 12 should emit milestones at 5 and 10.
        var store = CreateStoreWithOptions(milestoneFollowerInterval: 5);
        store.ProcessEvent(MakeStreamStarted());

        for (var i = 0; i < 12; i++)
        {
            store.ProcessEvent(MakeFollower($"user{i}", i));
        }

        var milestones = store.FlushPendingMilestones();
        Assert.Equal(2, milestones.Count);
        Assert.Equal(5, milestones[0].Threshold);
        Assert.Equal(10, milestones[1].Threshold);
    }

    [Fact]
    public void FlushPendingMilestones_ClearsPendingList()
    {
        var store = CreateStoreWithOptions(milestoneFollowerInterval: 3);
        store.ProcessEvent(MakeStreamStarted());

        for (var i = 0; i < 3; i++)
        {
            store.ProcessEvent(MakeFollower($"user{i}", i));
        }

        var first = store.FlushPendingMilestones();
        Assert.Single(first);

        // Second flush should return empty.
        var second = store.FlushPendingMilestones();
        Assert.Empty(second);
    }

    [Fact]
    public void FlushPendingMilestones_WithNoPending_ReturnsEmpty()
    {
        _sut.ProcessEvent(MakeStreamStarted());
        var milestones = _sut.FlushPendingMilestones();
        Assert.Empty(milestones);
    }

    // ── New Session Resets State ─────────────────────────────────────

    [Fact]
    public void NewStreamStarted_ResetsCounters()
    {
        _sut.ProcessEvent(MakeStreamStarted("ls-1"));
        _sut.ProcessEvent(MakeFollower("alice"));
        _sut.ProcessEvent(MakeStreamEnded("ls-1"));

        // Start a new session.
        _sut.ProcessEvent(MakeStreamStarted("ls-2", "New Stream"));

        Assert.Equal("ls-2", _sut.CurrentSession!.StreamId);
        Assert.Equal(0, _sut.CurrentSession.FollowersGained);
        Assert.Equal(0, _sut.CurrentSession.SubscribersGained);
        Assert.Empty(_sut.CurrentSession.ChatMessages);
    }

    // ── A.4: thread-safety, snapshots, CurrentViewers ────────────────

    [Fact]
    public void GetTimelineSnapshot_ReturnsMostRecent_Copy()
    {
        _sut.ProcessEvent(MakeStreamStarted("ls-1"));      // timeline[0]
        _sut.ProcessEvent(MakeFollower("alice"));           // timeline[1]
        _sut.ProcessEvent(MakeFollower("bob"));             // timeline[2]

        var snapshot = _sut.GetTimelineSnapshot(2);

        // Most recent 2, newest last.
        Assert.Equal(2, snapshot.Count);
        Assert.IsType<FollowerAdded>(snapshot[^1]);

        // Mutating the store after taking the snapshot does not affect it.
        _sut.ProcessEvent(MakeFollower("carol"));
        Assert.Equal(2, snapshot.Count);
    }

    [Fact]
    public void GetChatSnapshot_And_ErrorLogSnapshot_ReturnCopies()
    {
        _sut.ProcessEvent(MakeStreamStarted("ls-1"));
        _sut.ProcessEvent(MakeChat("dave", "hi"));
        _sut.AddHealthEntry(new ApiHealthEntry
        {
            Timestamp = BaseTime,
            Category = DiagnosticCategory.FeatureDegraded,
            Severity = DiagnosticSeverity.Warning,
            Message = "test"
        });

        var chat = _sut.GetChatSnapshot(10);
        var errors = _sut.GetErrorLogSnapshot(10);

        Assert.Single(chat);
        Assert.Single(errors);

        // Snapshots are detached copies.
        _sut.ProcessEvent(MakeChat("erin", "yo"));
        Assert.Single(chat);
    }

    [Fact]
    public void Snapshots_NoSession_ReturnEmpty()
    {
        Assert.Empty(_sut.GetTimelineSnapshot(100));
        Assert.Empty(_sut.GetChatSnapshot(100));
        Assert.Empty(_sut.GetErrorLogSnapshot(100));
    }

    [Fact]
    public void Stats_Include_CurrentViewers_And_Peak()
    {
        _sut.ProcessEvent(MakeStreamStarted("ls-1"));
        _sut.ProcessEvent(MakeViewerChange(previous: 0, current: 40));
        _sut.ProcessEvent(MakeViewerChange(previous: 40, current: 25));  // dropped

        var stats = _sut.GetCurrentStats();
        Assert.NotNull(stats);
        Assert.Equal(25, stats!.CurrentViewers);  // most recent
        Assert.Equal(40, stats.PeakViewers);       // high-water mark
    }

    [Fact]
    public async Task ConcurrentAccess_NoException_CountsAddUp()
    {
        _sut.ProcessEvent(MakeStreamStarted("ls-1"));

        const int perTask = 1000;
        var tasks = new List<Task>
        {
            Task.Run(() => { for (var i = 0; i < perTask; i++) _sut.ProcessEvent(MakeFollower("f" + i)); }),
            Task.Run(() => { for (var i = 0; i < perTask; i++) _sut.AddHealthEntry(new ApiHealthEntry { Timestamp = BaseTime, Category = DiagnosticCategory.FeatureDegraded, Severity = DiagnosticSeverity.Info, Message = "e" }); }),
            Task.Run(() => { for (var i = 0; i < perTask; i++) _ = _sut.GetCurrentStats(); }),
            Task.Run(() => { for (var i = 0; i < perTask; i++) _ = _sut.GetTimelineSnapshot(50); }),
        };

        await Task.WhenAll(tasks);

        // All 1000 followers were recorded; no torn state / exceptions.
        Assert.Equal(perTask, _sut.CurrentSession!.FollowersGained);
    }

    // ── B.2.1: hype ──────────────────────────────────────────────────

    [Fact]
    public void IncrementHype_NoSession_ReturnsZero()
    {
        Assert.Equal(0, _sut.IncrementHype());
        Assert.Equal(0, _sut.HypeCount);
    }

    [Fact]
    public void IncrementHype_Accumulates_ResetsOnNewSession()
    {
        _sut.ProcessEvent(MakeStreamStarted("ls-1"));
        Assert.Equal(1, _sut.IncrementHype());
        Assert.Equal(2, _sut.IncrementHype());
        Assert.Equal(2, _sut.HypeCount);

        // A new session resets hype.
        _sut.ProcessEvent(MakeStreamEnded("ls-1"));
        _sut.ProcessEvent(MakeStreamStarted("ls-2", "New"));
        Assert.Equal(0, _sut.HypeCount);
        Assert.Equal(1, _sut.IncrementHype());
    }

    [Fact]
    public void Stats_Include_Hype()
    {
        _sut.ProcessEvent(MakeStreamStarted("ls-1"));
        _sut.IncrementHype();
        _sut.IncrementHype();
        _sut.IncrementHype();

        Assert.Equal(3, _sut.GetCurrentStats()!.HypeCount);
    }
}
