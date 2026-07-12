using System.Text.Json;
using RumbleStreamCompanion.Core.Models.RumbleApi;

namespace RumbleStreamCompanion.Core.Tests.Models;

public class RumbleApiDeserializationTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = false
    };

    private static string LoadSample(string filename)
    {
        // Resolve path relative to the test project output directory.
        // The samples folder is copied via <Content Include="..\..\samples\**" CopyToOutputDirectory="PreserveNewest" />
        var path = Path.Combine(AppContext.BaseDirectory, "samples", filename);
        return File.ReadAllText(path);
    }

    [Fact]
    public void LiveResponse_DeserializesAllTopLevelFields()
    {
        var json = LoadSample("api-response-live.json");
        var response = JsonSerializer.Deserialize<RumbleLivestreamResponse>(json, JsonOptions);

        Assert.NotNull(response);
        Assert.Equal("livestream_data", response.Type);
        Assert.Equal("user_123", response.UserId);
        Assert.Equal("chan_456", response.ChannelId);
        Assert.NotNull(response.Now);
    }

    [Fact]
    public void LiveResponse_DeserializesFollowers()
    {
        var json = LoadSample("api-response-live.json");
        var response = JsonSerializer.Deserialize<RumbleLivestreamResponse>(json, JsonOptions)!;

        Assert.NotNull(response.Followers);
        Assert.Equal(1250, response.Followers.NumFollowers);
        Assert.Equal(1250, response.Followers.NumFollowersTotal);
        Assert.NotNull(response.Followers.LatestFollower);
        Assert.Equal("NewFollower99", response.Followers.LatestFollower.Username);
        Assert.Equal(3, response.Followers.RecentFollowers.Count);
    }

    [Fact]
    public void LiveResponse_DeserializesSubscribers()
    {
        var json = LoadSample("api-response-live.json");
        var response = JsonSerializer.Deserialize<RumbleLivestreamResponse>(json, JsonOptions)!;

        Assert.NotNull(response.Subscribers);
        Assert.Equal(85, response.Subscribers.NumSubscribers);
        Assert.NotNull(response.Subscribers.LatestSubscriber);
        Assert.Equal("LoyalSub", response.Subscribers.LatestSubscriber.Username);
        Assert.Equal(500, response.Subscribers.LatestSubscriber.AmountCents);
        Assert.Equal(5m, response.Subscribers.LatestSubscriber.AmountDollars);
    }

    [Fact]
    public void LiveResponse_DeserializesGiftedSubs()
    {
        var json = LoadSample("api-response-live.json");
        var response = JsonSerializer.Deserialize<RumbleLivestreamResponse>(json, JsonOptions)!;

        Assert.NotNull(response.GiftedSubs);
        Assert.Equal(12, response.GiftedSubs.NumGiftedSubs);
        Assert.NotNull(response.GiftedSubs.LatestGiftedSub);
        Assert.Equal("GenerousGifter", response.GiftedSubs.LatestGiftedSub.PurchasedBy);
        Assert.Equal(5, response.GiftedSubs.LatestGiftedSub.TotalGifts);
        Assert.Equal(3, response.GiftedSubs.LatestGiftedSub.RemainingGifts);
        Assert.Equal("rumble", response.GiftedSubs.LatestGiftedSub.GiftType);
        Assert.Equal(98765, response.GiftedSubs.LatestGiftedSub.VideoId);
    }

    [Fact]
    public void LiveResponse_DeserializesLivestreamMetadata()
    {
        var json = LoadSample("api-response-live.json");
        var response = JsonSerializer.Deserialize<RumbleLivestreamResponse>(json, JsonOptions)!;

        Assert.Single(response.Livestreams);
        var stream = response.Livestreams[0];
        Assert.Equal("stream_001", stream.Id);
        Assert.Equal("Saturday Night Gaming Stream!", stream.Title);
        Assert.True(stream.IsLive);
        Assert.Equal(347, stream.WatchingNow);
        Assert.Equal(120, stream.Likes);
        Assert.Equal(3, stream.Dislikes);
    }

    [Fact]
    public void LiveResponse_DeserializesStreamKey_AsSecret()
    {
        var json = LoadSample("api-response-live.json");
        var response = JsonSerializer.Deserialize<RumbleLivestreamResponse>(json, JsonOptions)!;

        // StreamKey is present in the raw response — RumbleApiClient will redact it before passing downstream
        var stream = response.Livestreams[0];
        Assert.Equal("SECRET_RTMP_KEY_DO_NOT_LEAK", stream.StreamKey);
    }

    [Fact]
    public void LiveResponse_DeserializesCategories()
    {
        var json = LoadSample("api-response-live.json");
        var response = JsonSerializer.Deserialize<RumbleLivestreamResponse>(json, JsonOptions)!;

        var cats = response.Livestreams[0].Categories;
        Assert.NotNull(cats);
        Assert.NotNull(cats.Primary);
        Assert.Equal("gaming", cats.Primary.Slug);
        Assert.Equal("Gaming", cats.Primary.Title);
        Assert.NotNull(cats.Secondary);
        Assert.Equal("simulators", cats.Secondary.Slug);
    }

    [Fact]
    public void LiveResponse_DeserializesChatMessages()
    {
        var json = LoadSample("api-response-live.json");
        var response = JsonSerializer.Deserialize<RumbleLivestreamResponse>(json, JsonOptions)!;

        var chat = response.Livestreams[0].Chat;
        Assert.NotNull(chat);
        Assert.NotNull(chat.LatestMessage);
        Assert.Equal("ChatFan1", chat.LatestMessage.Username);
        Assert.Equal("Great stream tonight!", chat.LatestMessage.Text);
        Assert.Single(chat.LatestMessage.Badges);
        Assert.Equal("premium", chat.LatestMessage.Badges[0]);
        Assert.Equal(2, chat.RecentMessages.Count);
    }

    [Fact]
    public void LiveResponse_DeserializesRants()
    {
        var json = LoadSample("api-response-live.json");
        var response = JsonSerializer.Deserialize<RumbleLivestreamResponse>(json, JsonOptions)!;

        var chat = response.Livestreams[0].Chat!;
        Assert.NotNull(chat.LatestRant);
        Assert.Equal("BigSpender", chat.LatestRant.Username);
        Assert.Equal(2000, chat.LatestRant.AmountCents);
        Assert.Equal(20m, chat.LatestRant.AmountDollars);
        Assert.Equal("Keep up the great content!", chat.LatestRant.Text);
        Assert.NotNull(chat.LatestRant.ExpiresOn);
        Assert.Equal(3, chat.LatestRant.Badges.Count);
        Assert.Single(chat.RecentRants);
    }

    [Fact]
    public void OfflineResponse_HasEmptyLivestreams()
    {
        var json = LoadSample("api-response-offline.json");
        var response = JsonSerializer.Deserialize<RumbleLivestreamResponse>(json, JsonOptions)!;

        Assert.Empty(response.Livestreams);
        Assert.NotNull(response.Followers);
        Assert.Equal(1252, response.Followers.NumFollowersTotal);
    }

    [Fact]
    public void OfflineResponse_HandlesNullLatestGiftedSub()
    {
        var json = LoadSample("api-response-offline.json");
        var response = JsonSerializer.Deserialize<RumbleLivestreamResponse>(json, JsonOptions)!;

        Assert.NotNull(response.GiftedSubs);
        Assert.Null(response.GiftedSubs.LatestGiftedSub);
        Assert.Empty(response.GiftedSubs.RecentGiftedSubs);
    }

    [Fact]
    public void UnknownFields_CapturedInExtensionData()
    {
        // Simulate Rumble adding a new field we don't model yet
        var json = """
        {
          "followers": {
            "num_followers": 10,
            "num_followers_total": 10,
            "recent_followers": [],
            "brand_new_field": "surprise!"
          },
          "livestreams": []
        }
        """;

        var response = JsonSerializer.Deserialize<RumbleLivestreamResponse>(json, JsonOptions)!;
        Assert.NotNull(response.Followers);
        Assert.NotNull(response.Followers.ExtensionData);
        Assert.True(response.Followers.ExtensionData.ContainsKey("brand_new_field"));
        Assert.Equal("surprise!", response.Followers.ExtensionData["brand_new_field"].GetString());
    }

    [Fact]
    public void RoundTrip_SerializeAndDeserializePreservesData()
    {
        var json = LoadSample("api-response-live.json");
        var original = JsonSerializer.Deserialize<RumbleLivestreamResponse>(json, JsonOptions)!;

        var reserialized = JsonSerializer.Serialize(original, JsonOptions);
        var roundTripped = JsonSerializer.Deserialize<RumbleLivestreamResponse>(reserialized, JsonOptions)!;

        Assert.Equal(original.Type, roundTripped.Type);
        Assert.Equal(original.UserId, roundTripped.UserId);
        Assert.Equal(original.Followers!.NumFollowersTotal, roundTripped.Followers!.NumFollowersTotal);
        Assert.Equal(original.Livestreams.Count, roundTripped.Livestreams.Count);
        Assert.Equal(original.Livestreams[0].WatchingNow, roundTripped.Livestreams[0].WatchingNow);
    }
}
