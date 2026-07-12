// V1.5 bonus: demo-mode API client (B.8.2). Drives every overlay/alert/command/game with
// synthetic data instead of polling Rumble, so the whole app is exercisable while offline.
using System.Text.Json;
using System.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Core.Interfaces;
using RumbleStreamCompanion.Core.Models.RumbleApi;
using RumbleStreamCompanion.Core.Results;

namespace RumbleStreamCompanion.Services;

/// <summary>
/// A fake <see cref="IRumbleApiClient"/> that returns a live-looking snapshot which evolves
/// each poll: the viewer count random-walks and, every few polls, a synthetic follower and
/// chat message appear (with fresh timestamps) so <c>EventDiffService</c> emits real events.
/// Registered instead of the HTTP client when <c>RumbleApi.UseSampleData</c> is true.
/// </summary>
public sealed class SampleDataApiClient : IRumbleApiClient
{
    private static readonly JsonSerializerOptions JsonOptions = RumbleApiClient.CreateJsonOptions();
    private static readonly string[] SampleChatLines =
    [
        "Let's go!", "gg", "!uptime", "!hype", "great stream", "poggers", "!viewers", "first!"
    ];

    private readonly ILogger<SampleDataApiClient> _logger;
    private readonly RumbleLivestreamResponse _base;
    private readonly SampleBurstOptions _burst;
    private readonly Lock _lock = new();

    private readonly List<Follower> _recentFollowers = [];
    private readonly List<ChatMessage> _recentChat = [];
    private int _viewers;
    private int _likes;
    private int _addedFollowers;
    private int _pollCount;

    public SampleDataApiClient(IOptions<RumbleApiOptions> options, ILogger<SampleDataApiClient> logger)
    {
        _logger = logger;
        _base = LoadSample(options.Value.SampleDataPath);
        _burst = options.Value.SampleBurst;

        var ls = _base.Livestreams.Count > 0 ? _base.Livestreams[0] : null;
        _viewers = ls?.WatchingNow > 0 ? ls.WatchingNow : 25;
        _likes = ls?.Likes ?? 0;
        if (_base.Followers?.RecentFollowers is { } rf) _recentFollowers.AddRange(rf);
        if (ls?.Chat?.RecentMessages is { } rm) _recentChat.AddRange(rm);

        _logger.LogInformation("SampleDataApiClient active — demo mode (no live Rumble polling)");
    }

    public Task<RumbleApiResult> PollAsync(CancellationToken cancellationToken)
    {
        RumbleLivestreamResponse snapshot;
        lock (_lock)
        {
            _pollCount++;
            var now = DateTimeOffset.UtcNow;

            // Viewer count random-walks ±~10%.
            var swing = Math.Max(1, (int)Math.Round(_viewers * 0.10));
            _viewers = Math.Max(0, _viewers + Random.Shared.Next(-swing, swing + 1));

            // Every 3rd poll a new follower + chat message arrive.
            if (_pollCount % 3 == 0)
            {
                _addedFollowers++;
                _likes += Random.Shared.Next(0, 3);
                _recentFollowers.Add(new Follower { Username = "DemoFan" + _pollCount, FollowedOn = now });
                _recentChat.Add(new ChatMessage
                {
                    Username = "DemoViewer" + _pollCount,
                    Text = SampleChatLines[Random.Shared.Next(SampleChatLines.Length)],
                    CreatedOn = now,
                    Badges = []
                });
                Trim(_recentFollowers, 10);
                Trim(_recentChat, 15);
            }

            // Chat-burst (B4): on burst polls, inject a spike of extra messages so a Sentinel
            // chat-rate spike test can be tripped — the steady cadence above never can. The trim
            // cap is widened to the burst size so every burst message survives into this snapshot
            // for EventDiffService to diff into ChatMessageReceived events.
            if (_burst.EveryNPolls > 0 && _burst.Messages > 0 && _pollCount % _burst.EveryNPolls == 0)
            {
                for (var i = 0; i < _burst.Messages; i++)
                {
                    _recentChat.Add(new ChatMessage
                    {
                        Username = $"DemoBurst{_pollCount}_{i}",
                        Text = SampleChatLines[Random.Shared.Next(SampleChatLines.Length)],
                        CreatedOn = now,
                        Badges = []
                    });
                }
                Trim(_recentChat, _burst.Messages + 15);
                _logger.LogDebug(
                    "SampleDataApiClient injected a burst of {Count} chat messages on poll {Poll}",
                    _burst.Messages, _pollCount);
            }

            snapshot = BuildSnapshot(now);
        }

        return Task.FromResult<RumbleApiResult>(
            new RumbleApiResult.Success(snapshot, Random.Shared.Next(20, 80), DateTimeOffset.UtcNow));
    }

    private RumbleLivestreamResponse BuildSnapshot(DateTimeOffset now)
    {
        var baseLs = _base.Livestreams.Count > 0 ? _base.Livestreams[0] : new Livestream();
        var baseChat = baseLs.Chat ?? new ChatData();
        var chat = baseChat with
        {
            RecentMessages = [.. _recentChat],
            LatestMessage = _recentChat.Count > 0 ? _recentChat[^1] : baseChat.LatestMessage
        };
        var livestream = baseLs with
        {
            // First poll reports offline; from the second poll on it is live, so
            // EventDiffService sees the not-live -> live transition and emits StreamStarted
            // (it never emits a transition on the very first poll).
            IsLive = _pollCount > 1,
            WatchingNow = _viewers,
            Likes = _likes,
            Chat = chat
        };

        var baseFollowers = _base.Followers ?? new FollowersData();
        var followers = baseFollowers with
        {
            RecentFollowers = [.. _recentFollowers],
            LatestFollower = _recentFollowers.Count > 0 ? _recentFollowers[^1] : baseFollowers.LatestFollower,
            NumFollowers = baseFollowers.NumFollowers + _addedFollowers,
            NumFollowersTotal = baseFollowers.NumFollowersTotal + _addedFollowers
        };

        return _base with { Now = now, Livestreams = [livestream], Followers = followers };
    }

    private RumbleLivestreamResponse LoadSample(string path)
    {
        var resolved = Path.IsPathRooted(path) ? path : Path.Combine(AppContext.BaseDirectory, path);
        try
        {
            var json = File.ReadAllText(resolved);
            var data = JsonSerializer.Deserialize<RumbleLivestreamResponse>(json, JsonOptions);
            if (data is not null)
                return data;
            _logger.LogWarning("Sample data at {Path} deserialized to null — using a minimal live snapshot", resolved);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load sample data from {Path} — using a minimal live snapshot", resolved);
        }

        return new RumbleLivestreamResponse
        {
            Now = DateTimeOffset.UtcNow,
            Livestreams = [new Livestream { IsLive = true, WatchingNow = 25, Title = "Demo Stream" }]
        };
    }

    private static void Trim<T>(List<T> list, int max)
    {
        while (list.Count > max) list.RemoveAt(0);
    }
}
