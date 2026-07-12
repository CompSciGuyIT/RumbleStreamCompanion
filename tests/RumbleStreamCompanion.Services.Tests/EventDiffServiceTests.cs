using Microsoft.Extensions.Logging.Abstractions;
using RumbleStreamCompanion.Core.Models.Events;
using RumbleStreamCompanion.Core.Models.RumbleApi;
using RumbleStreamCompanion.Services;
using RumbleStreamCompanion.Services.Dedup;

namespace RumbleStreamCompanion.Services.Tests;

public class EventDiffServiceTests
{
    private readonly EventDiffService _sut;

    public EventDiffServiceTests()
    {
        _sut = new EventDiffService(NullLogger<EventDiffService>.Instance);
    }

    // ── Helpers ──────────────────────────────────────────────────────

    private static readonly DateTimeOffset BaseTime = new(2026, 4, 19, 12, 0, 0, TimeSpan.Zero);

    private static RumbleLivestreamResponse MakeResponse(
        List<Follower>? followers = null,
        List<Subscriber>? subscribers = null,
        List<GiftedSub>? giftedSubs = null,
        List<Livestream>? livestreams = null,
        int followerCount = 0,
        int subscriberCount = 0,
        int giftedSubCount = 0)
    {
        return new RumbleLivestreamResponse
        {
            Now = BaseTime,
            Type = "video",
            UserId = "u1",
            ChannelId = "c1",
            Followers = new FollowersData
            {
                NumFollowers = followerCount,
                NumFollowersTotal = followerCount,
                RecentFollowers = followers ?? []
            },
            Subscribers = new SubscribersData
            {
                NumSubscribers = subscriberCount,
                RecentSubscribers = subscribers ?? []
            },
            GiftedSubs = new GiftedSubsData
            {
                NumGiftedSubs = giftedSubCount,
                RecentGiftedSubs = giftedSubs ?? []
            },
            Livestreams = livestreams ?? []
        };
    }

    private static Livestream MakeLivestream(
        string id = "ls-1",
        bool isLive = true,
        int watchingNow = 10,
        string title = "Test Stream",
        List<ChatMessage>? messages = null,
        List<Rant>? rants = null)
    {
        return new Livestream
        {
            Id = id,
            Title = title,
            IsLive = isLive,
            WatchingNow = watchingNow,
            CreatedOn = BaseTime,
            Categories = new LivestreamCategories
            {
                Primary = new CategoryInfo { Slug = "gaming", Title = "Gaming" }
            },
            Chat = new ChatData
            {
                RecentMessages = messages ?? [],
                RecentRants = rants ?? []
            }
        };
    }

    private static Follower MakeFollower(string username, int secondsOffset = 0)
    {
        return new Follower
        {
            Username = username,
            FollowedOn = BaseTime.AddSeconds(secondsOffset)
        };
    }

    private static Subscriber MakeSubscriber(string username, int amountCents = 500, int amountDollars = 5, int secondsOffset = 0)
    {
        return new Subscriber
        {
            Username = username,
            AmountCents = amountCents,
            AmountDollars = amountDollars,
            SubscribedOn = BaseTime.AddSeconds(secondsOffset)
        };
    }

    private static GiftedSub MakeGiftedSub(string purchasedBy, int videoId = 100, int totalGifts = 5, int remainingGifts = 3)
    {
        return new GiftedSub
        {
            PurchasedBy = purchasedBy,
            VideoId = videoId,
            TotalGifts = totalGifts,
            RemainingGifts = remainingGifts,
            GiftType = "monthly"
        };
    }

    private static ChatMessage MakeChatMessage(string username, string text, int secondsOffset = 0)
    {
        return new ChatMessage
        {
            Username = username,
            Text = text,
            CreatedOn = BaseTime.AddSeconds(secondsOffset),
            Badges = []
        };
    }

    private static Rant MakeRant(string username, string text, int amountCents = 500, int amountDollars = 5, int secondsOffset = 0)
    {
        return new Rant
        {
            Username = username,
            Text = text,
            AmountCents = amountCents,
            AmountDollars = amountDollars,
            CreatedOn = BaseTime.AddSeconds(secondsOffset),
            Badges = []
        };
    }

    // ── First Poll ──────────────────────────────────────────────────

    [Fact]
    public void FirstPoll_WithFollowers_EmitsFollowerAddedForEach()
    {
        var response = MakeResponse(followers: [MakeFollower("alice"), MakeFollower("bob", 1)]);

        var events = _sut.Diff(response, null);

        Assert.Equal(2, events.OfType<FollowerAdded>().Count());
        Assert.Contains(events, e => e is FollowerAdded { Username: "alice" });
        Assert.Contains(events, e => e is FollowerAdded { Username: "bob" });
    }

    [Fact]
    public void FirstPoll_DoesNotEmitStreamStarted()
    {
        // On first poll, we record the live state but don't emit a transition.
        var ls = MakeLivestream(isLive: true);
        var response = MakeResponse(livestreams: [ls]);

        var events = _sut.Diff(response, null);

        Assert.DoesNotContain(events, e => e is StreamStarted);
    }

    // ── Follower Dedup ──────────────────────────────────────────────

    [Fact]
    public void SecondPoll_SameFollowers_NoDuplicateEvents()
    {
        var follower = MakeFollower("alice");
        var response = MakeResponse(followers: [follower]);

        _sut.Diff(response, null); // first poll — seeds the seen set
        var events = _sut.Diff(response, response); // second poll — same data

        Assert.DoesNotContain(events, e => e is FollowerAdded);
    }

    [Fact]
    public void SecondPoll_NewFollower_EmitsOnlyNewOne()
    {
        var alice = MakeFollower("alice");
        var bob = MakeFollower("bob", 1);
        var response1 = MakeResponse(followers: [alice]);
        var response2 = MakeResponse(followers: [alice, bob]);

        _sut.Diff(response1, null);
        var events = _sut.Diff(response2, response1);

        var added = events.OfType<FollowerAdded>().ToList();
        Assert.Single(added);
        Assert.Equal("bob", added[0].Username);
    }

    // ── Subscriber Dedup ────────────────────────────────────────────

    [Fact]
    public void NewSubscriber_EmitsSubscriberAdded()
    {
        var sub = MakeSubscriber("charlie", amountCents: 999, amountDollars: 9);
        var response = MakeResponse(subscribers: [sub]);

        var events = _sut.Diff(response, null);

        var added = events.OfType<SubscriberAdded>().Single();
        Assert.Equal("charlie", added.Username);
        Assert.Equal(999, added.AmountCents);
        Assert.Equal(9m, added.AmountDollars);
    }

    [Fact]
    public void SameSubscriber_NotReEmitted()
    {
        var sub = MakeSubscriber("charlie");
        var response = MakeResponse(subscribers: [sub]);

        _sut.Diff(response, null);
        var events = _sut.Diff(response, response);

        Assert.DoesNotContain(events, e => e is SubscriberAdded);
    }

    // ── Gifted Sub Dedup ────────────────────────────────────────────

    [Fact]
    public void NewGiftedSub_EmitsGiftedSubReceived()
    {
        var gs = MakeGiftedSub("donor", videoId: 200, totalGifts: 10, remainingGifts: 8);
        var response = MakeResponse(giftedSubs: [gs]);

        var events = _sut.Diff(response, null);

        var received = events.OfType<GiftedSubReceived>().Single();
        Assert.Equal("donor", received.PurchasedBy);
        Assert.Equal(10, received.TotalGifts);
        Assert.Equal(8, received.RemainingGifts);
        Assert.Equal(200, received.VideoId);
    }

    [Fact]
    public void GiftedSub_RemainingGiftsChanges_NotReEmitted()
    {
        // Same (purchased_by, video_id, total_gifts) but remaining_gifts dropped.
        // Should NOT re-emit because remaining_gifts is excluded from the composite key.
        var gs1 = MakeGiftedSub("donor", videoId: 200, totalGifts: 10, remainingGifts: 8);
        var gs2 = MakeGiftedSub("donor", videoId: 200, totalGifts: 10, remainingGifts: 5);
        var response1 = MakeResponse(giftedSubs: [gs1]);
        var response2 = MakeResponse(giftedSubs: [gs2]);

        _sut.Diff(response1, null);
        var events = _sut.Diff(response2, response1);

        Assert.DoesNotContain(events, e => e is GiftedSubReceived);
    }

    // ── Chat Message Dedup ──────────────────────────────────────────

    [Fact]
    public void NewChatMessage_EmitsChatMessageReceived()
    {
        var msg = MakeChatMessage("alice", "Hello world", secondsOffset: 0);
        var ls = MakeLivestream(messages: [msg]);
        var response = MakeResponse(livestreams: [ls]);

        var events = _sut.Diff(response, null);

        var received = events.OfType<ChatMessageReceived>().Single();
        Assert.Equal("alice", received.Username);
        Assert.Equal("Hello world", received.Text);
    }

    [Fact]
    public void SameUserSameSecondDifferentText_BothEmitted()
    {
        // Two messages from same user at same second — different text should produce different keys.
        var msg1 = MakeChatMessage("alice", "Hello", secondsOffset: 0);
        var msg2 = MakeChatMessage("alice", "Goodbye", secondsOffset: 0);
        var ls = MakeLivestream(messages: [msg1, msg2]);
        var response = MakeResponse(livestreams: [ls]);

        var events = _sut.Diff(response, null);

        var chatEvents = events.OfType<ChatMessageReceived>().ToList();
        Assert.Equal(2, chatEvents.Count);
    }

    [Fact]
    public void DuplicateChatMessage_NotReEmitted()
    {
        var msg = MakeChatMessage("alice", "Hello", secondsOffset: 0);
        var ls = MakeLivestream(messages: [msg]);
        var response = MakeResponse(livestreams: [ls]);

        _sut.Diff(response, null);
        var events = _sut.Diff(response, response);

        Assert.DoesNotContain(events, e => e is ChatMessageReceived);
    }

    // ── Rant Dedup ──────────────────────────────────────────────────

    [Fact]
    public void NewRant_EmitsRantReceived()
    {
        var rant = MakeRant("bob", "Great stream!", amountCents: 500, amountDollars: 5, secondsOffset: 0);
        var ls = MakeLivestream(rants: [rant]);
        var response = MakeResponse(livestreams: [ls]);

        var events = _sut.Diff(response, null);

        var received = events.OfType<RantReceived>().Single();
        Assert.Equal("bob", received.Username);
        Assert.Equal(500, received.AmountCents);
        Assert.Equal(5m, received.AmountDollars);
        Assert.Equal("Great stream!", received.Message);
    }

    [Fact]
    public void DuplicateRant_NotReEmitted()
    {
        var rant = MakeRant("bob", "Great stream!", amountCents: 500, secondsOffset: 0);
        var ls = MakeLivestream(rants: [rant]);
        var response = MakeResponse(livestreams: [ls]);

        _sut.Diff(response, null);
        var events = _sut.Diff(response, response);

        Assert.DoesNotContain(events, e => e is RantReceived);
    }

    // ── Viewer Count ────────────────────────────────────────────────

    [Fact]
    public void ViewerCountChange_EmitsViewerCountChanged()
    {
        var ls1 = MakeLivestream(watchingNow: 10);
        var ls2 = MakeLivestream(watchingNow: 25);
        var response1 = MakeResponse(livestreams: [ls1]);
        var response2 = MakeResponse(livestreams: [ls2]);

        _sut.Diff(response1, null); // first poll — records count 10
        var events = _sut.Diff(response2, response1); // count changed to 25

        var vc = events.OfType<ViewerCountChanged>().Single();
        Assert.Equal(10, vc.Previous);
        Assert.Equal(25, vc.Current);
    }

    [Fact]
    public void ViewerCountSame_NoEvent()
    {
        var ls = MakeLivestream(watchingNow: 10);
        var response = MakeResponse(livestreams: [ls]);

        _sut.Diff(response, null);
        var events = _sut.Diff(response, response);

        Assert.DoesNotContain(events, e => e is ViewerCountChanged);
    }

    [Fact]
    public void FirstPoll_NoViewerCountEvent()
    {
        // First poll records the count but does not emit a change event.
        var ls = MakeLivestream(watchingNow: 42);
        var response = MakeResponse(livestreams: [ls]);

        var events = _sut.Diff(response, null);

        Assert.DoesNotContain(events, e => e is ViewerCountChanged);
    }

    // ── Stream Transitions ──────────────────────────────────────────

    [Fact]
    public void StreamGoesLive_EmitsStreamStarted()
    {
        var offlineResponse = MakeResponse(livestreams: []);
        var liveResponse = MakeResponse(livestreams: [MakeLivestream(isLive: true)]);

        _sut.Diff(offlineResponse, null); // first poll — offline
        var events = _sut.Diff(liveResponse, offlineResponse); // now live

        var started = events.OfType<StreamStarted>().Single();
        Assert.Equal("ls-1", started.StreamId);
        Assert.Equal("Test Stream", started.Title);
        Assert.Equal("Gaming", started.Category);
    }

    [Fact]
    public void StreamGoesOffline_EmitsStreamEnded()
    {
        var liveResponse = MakeResponse(livestreams: [MakeLivestream(isLive: true)]);
        var offlineResponse = MakeResponse(livestreams: []);

        _sut.Diff(liveResponse, null); // first poll — live
        var events = _sut.Diff(offlineResponse, liveResponse); // now offline

        var ended = events.OfType<StreamEnded>().Single();
        Assert.Equal("ls-1", ended.StreamId);
    }

    [Fact]
    public void StreamEnded_ResetsDedupState_NewFollowersDetectedAfterRestart()
    {
        // 1. Go live with alice as follower.
        var alice = MakeFollower("alice");
        var liveResponse = MakeResponse(
            followers: [alice],
            livestreams: [MakeLivestream(isLive: true)]);
        _sut.Diff(liveResponse, null);

        // 2. Stream ends.
        var offlineResponse = MakeResponse(livestreams: []);
        _sut.Diff(offlineResponse, liveResponse);

        // 3. Stream restarts — alice is still in the recent list.
        // Because dedup was reset on stream end, alice should be emitted again.
        var liveResponse2 = MakeResponse(
            followers: [alice],
            livestreams: [MakeLivestream(id: "ls-2", isLive: true)]);
        var events = _sut.Diff(liveResponse2, offlineResponse);

        Assert.Contains(events, e => e is FollowerAdded { Username: "alice" });
    }

    // ── Offline Response ────────────────────────────────────────────

    [Fact]
    public void OfflineResponse_NoLivestreams_NoErrors()
    {
        var response = MakeResponse(livestreams: []);
        var events = _sut.Diff(response, null);

        Assert.DoesNotContain(events, e => e is StreamStarted or StreamEnded or ViewerCountChanged);
    }

    // ── Empty lists ─────────────────────────────────────────────────

    [Fact]
    public void EmptyFollowerList_NoEvents()
    {
        var response = MakeResponse(followers: []);
        var events = _sut.Diff(response, null);

        Assert.DoesNotContain(events, e => e is FollowerAdded);
    }

    // ── Mixed events in single poll ─────────────────────────────────

    [Fact]
    public void MixedEvents_AllDetectedInSinglePoll()
    {
        var follower = MakeFollower("alice", 0);
        var subscriber = MakeSubscriber("bob", 500, 5, 1);
        var giftedSub = MakeGiftedSub("donor", 100, 10, 8);
        var chatMsg = MakeChatMessage("charlie", "Hi there", 2);
        var rant = MakeRant("dave", "Love it!", 1000, 10, 3);

        var ls = MakeLivestream(messages: [chatMsg], rants: [rant]);
        var response = MakeResponse(
            followers: [follower],
            subscribers: [subscriber],
            giftedSubs: [giftedSub],
            livestreams: [ls]);

        var events = _sut.Diff(response, null);

        Assert.Contains(events, e => e is FollowerAdded { Username: "alice" });
        Assert.Contains(events, e => e is SubscriberAdded { Username: "bob" });
        Assert.Contains(events, e => e is GiftedSubReceived { PurchasedBy: "donor" });
        Assert.Contains(events, e => e is ChatMessageReceived { Username: "charlie" });
        Assert.Contains(events, e => e is RantReceived { Username: "dave" });
    }
}

// ── SeenKeysWindow Unit Tests ───────────────────────────────────────

public class SeenKeysWindowTests
{
    [Fact]
    public void TryAdd_NewKey_ReturnsTrue()
    {
        var window = new SeenKeysWindow(10);
        Assert.True(window.TryAdd("key1"));
    }

    [Fact]
    public void TryAdd_DuplicateKey_ReturnsFalse()
    {
        var window = new SeenKeysWindow(10);
        window.TryAdd("key1");
        Assert.False(window.TryAdd("key1"));
    }

    [Fact]
    public void TryAdd_AtCapacity_EvictsOldest()
    {
        var window = new SeenKeysWindow(3);
        window.TryAdd("a");
        window.TryAdd("b");
        window.TryAdd("c");

        // At capacity — adding "d" should evict "a".
        Assert.True(window.TryAdd("d"));
        Assert.False(window.Contains("a"));
        Assert.True(window.Contains("b"));
        Assert.True(window.Contains("c"));
        Assert.True(window.Contains("d"));
        Assert.Equal(3, window.Count);
    }

    [Fact]
    public void Clear_RemovesAllKeys()
    {
        var window = new SeenKeysWindow(10);
        window.TryAdd("a");
        window.TryAdd("b");
        window.Clear();

        Assert.Equal(0, window.Count);
        Assert.True(window.TryAdd("a")); // can add again after clear
    }
}

// ── CompositeKeyBuilder Unit Tests ──────────────────────────────────

public class CompositeKeyBuilderTests
{
    [Fact]
    public void ForFollower_DifferentUsernames_DifferentKeys()
    {
        var time = new DateTimeOffset(2026, 4, 19, 0, 0, 0, TimeSpan.Zero);
        var f1 = new Follower { Username = "alice", FollowedOn = time };
        var f2 = new Follower { Username = "bob", FollowedOn = time };

        Assert.NotEqual(CompositeKeyBuilder.ForFollower(f1), CompositeKeyBuilder.ForFollower(f2));
    }

    [Fact]
    public void ForFollower_SameUserDifferentTime_DifferentKeys()
    {
        var f1 = new Follower { Username = "alice", FollowedOn = new DateTimeOffset(2026, 4, 19, 0, 0, 0, TimeSpan.Zero) };
        var f2 = new Follower { Username = "alice", FollowedOn = new DateTimeOffset(2026, 4, 19, 0, 0, 1, TimeSpan.Zero) };

        Assert.NotEqual(CompositeKeyBuilder.ForFollower(f1), CompositeKeyBuilder.ForFollower(f2));
    }

    [Fact]
    public void ForGiftedSub_ExcludesRemainingGifts()
    {
        var g1 = new GiftedSub { PurchasedBy = "donor", VideoId = 100, TotalGifts = 10, RemainingGifts = 8 };
        var g2 = new GiftedSub { PurchasedBy = "donor", VideoId = 100, TotalGifts = 10, RemainingGifts = 2 };

        // Same key even though RemainingGifts differs.
        Assert.Equal(CompositeKeyBuilder.ForGiftedSub(g1), CompositeKeyBuilder.ForGiftedSub(g2));
    }

    [Fact]
    public void ForChatMessage_SameUserSameTime_DifferentText_DifferentKeys()
    {
        var time = new DateTimeOffset(2026, 4, 19, 0, 0, 0, TimeSpan.Zero);
        var m1 = new ChatMessage { Username = "alice", Text = "Hello", CreatedOn = time };
        var m2 = new ChatMessage { Username = "alice", Text = "Goodbye", CreatedOn = time };

        Assert.NotEqual(CompositeKeyBuilder.ForChatMessage(m1), CompositeKeyBuilder.ForChatMessage(m2));
    }

    [Fact]
    public void HashText_SameInput_SameOutput()
    {
        var hash1 = CompositeKeyBuilder.HashText("Hello world");
        var hash2 = CompositeKeyBuilder.HashText("Hello world");
        Assert.Equal(hash1, hash2);
    }

    [Fact]
    public void HashText_DifferentInput_DifferentOutput()
    {
        var hash1 = CompositeKeyBuilder.HashText("Hello");
        var hash2 = CompositeKeyBuilder.HashText("Goodbye");
        Assert.NotEqual(hash1, hash2);
    }
}
