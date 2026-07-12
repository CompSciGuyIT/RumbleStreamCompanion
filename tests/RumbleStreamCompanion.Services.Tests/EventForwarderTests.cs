using System.Threading.Channels;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Core.Models.Events;
using RumbleStreamCompanion.Services.EventBus;

namespace RumbleStreamCompanion.Services.Tests;

public class EventForwarderTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 7, 8, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void GenerateUlid_Returns26CharString()
    {
        var ulid = EventForwarder.GenerateUlid();

        ulid.Should().HaveLength(26);
        ulid.Should().MatchRegex("^[0-9A-HJKMNP-TV-Z]{26}$");
    }

    [Fact]
    public void GenerateUlid_IsLexicographicallyOrdered()
    {
        var first = EventForwarder.GenerateUlid();
        Thread.Sleep(2); // Ensure timestamp differs.
        var second = EventForwarder.GenerateUlid();

        string.Compare(first, second, StringComparison.Ordinal).Should().BeLessThan(0);
    }

    [Fact]
    public void GenerateUlid_ProducesUniqueValues()
    {
        var ulids = Enumerable.Range(0, 100).Select(_ => EventForwarder.GenerateUlid()).ToList();

        ulids.Distinct().Should().HaveCount(100);
    }

    [Theory]
    [InlineData("rsc.stream.started")]
    [InlineData("rsc.stream.ended")]
    [InlineData("rsc.follower.added")]
    [InlineData("rsc.rant")]
    [InlineData("rsc.golive.intent")]
    public void KindStrings_FollowContractConvention(string kind)
    {
        // Verify kind strings follow the contracts §4 dotted.lowercase convention.
        kind.Should().StartWith("rsc.");
        kind.Should().MatchRegex("^[a-z.]+$");
    }

    [Fact]
    public async Task EventForwarder_SubscribesToBroadcaster_AndProcessesEvents()
    {
        // Arrange: create a broadcaster and forwarder.
        var channel = Channel.CreateUnbounded<StreamEvent>(new UnboundedChannelOptions
        {
            SingleWriter = true,
            SingleReader = true
        });
        var broadcaster = new EventBroadcaster(
            channel.Reader,
            NullLogger<EventBroadcaster>.Instance);

        var forwarderOptions = Options.Create(new ForwarderOptions
        {
            Enabled = true,
            SentinelIngestUrl = "http://localhost:9999/ingest", // Nothing listening — that's fine.
            MaxQueueSize = 10,
            MaxRetries = 0, // Don't retry — just drop.
            RetryDelayMs = 1
        });

        // We need an IHttpClientFactory. Use a simple stub.
        var httpFactory = new StubHttpClientFactory();

        var forwarder = new EventForwarder(
            broadcaster,
            httpFactory,
            forwarderOptions,
            NullLogger<EventForwarder>.Instance);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        // Start broadcaster and forwarder.
        await broadcaster.StartAsync(cts.Token);
        await forwarder.StartAsync(cts.Token);

        // Allow background tasks to fully start and subscribe.
        await Task.Delay(200, cts.Token);

        // Write a recognizable event.
        var follower = new FollowerAdded
        {
            Username = "testuser",
            FollowedOn = BaseTime
        };
        await channel.Writer.WriteAsync(follower, cts.Token);

        // Wait for the event to flow through broadcaster → forwarder → send queue → HTTP.
        var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (httpFactory.RequestCount == 0 && DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(50, cts.Token);
        }

        // The forwarder should have attempted to send (and failed since nothing is listening).
        // The important thing is it didn't crash and processed the event.
        httpFactory.RequestCount.Should().BeGreaterThan(0);

        // Shutdown.
        await forwarder.StopAsync(CancellationToken.None);
        channel.Writer.TryComplete();
        await broadcaster.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task EventForwarder_IgnoresUnmappedEvents()
    {
        var channel = Channel.CreateUnbounded<StreamEvent>(new UnboundedChannelOptions
        {
            SingleWriter = true,
            SingleReader = true
        });
        var broadcaster = new EventBroadcaster(
            channel.Reader,
            NullLogger<EventBroadcaster>.Instance);

        var forwarderOptions = Options.Create(new ForwarderOptions
        {
            Enabled = true,
            SentinelIngestUrl = "http://localhost:9999/ingest",
            MaxQueueSize = 10,
            MaxRetries = 0,
            RetryDelayMs = 1
        });

        var httpFactory = new StubHttpClientFactory();
        var forwarder = new EventForwarder(
            broadcaster,
            httpFactory,
            forwarderOptions,
            NullLogger<EventForwarder>.Instance);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await broadcaster.StartAsync(cts.Token);
        await forwarder.StartAsync(cts.Token);

        // Allow background tasks to fully start.
        await Task.Delay(200, cts.Token);

        // Write an event type that's NOT in the KindMap (ViewerCountChanged).
        var viewerEvent = new ViewerCountChanged
        {
            Previous = 0,
            Current = 42,
            OccurredAt = BaseTime
        };
        await channel.Writer.WriteAsync(viewerEvent, cts.Token);

        // Wait a bit, then verify no request was made.
        await Task.Delay(500, cts.Token);

        // No HTTP request should have been made.
        httpFactory.RequestCount.Should().Be(0);

        await forwarder.StopAsync(CancellationToken.None);
        channel.Writer.TryComplete();
        await broadcaster.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task EventForwarder_FlushesStreamEnded_OnShutdown_WhenStreamLive()
    {
        // B1: a stream is live (StreamStarted forwarded, no StreamEnded) → StopAsync must POST
        // one final rsc.stream.ended so Sentinel doesn't hang on STREAMING.
        var channel = Channel.CreateUnbounded<StreamEvent>(new UnboundedChannelOptions
        {
            SingleWriter = true,
            SingleReader = true
        });
        var broadcaster = new EventBroadcaster(channel.Reader, NullLogger<EventBroadcaster>.Instance);
        var forwarderOptions = Options.Create(new ForwarderOptions
        {
            Enabled = true,
            SentinelIngestUrl = "http://localhost:9999/ingest",
            MaxQueueSize = 10,
            MaxRetries = 0,
            RetryDelayMs = 1
        });
        var httpFactory = new CapturingHttpClientFactory();
        var forwarder = new EventForwarder(
            broadcaster, httpFactory, forwarderOptions, NullLogger<EventForwarder>.Instance);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await broadcaster.StartAsync(cts.Token);
        await forwarder.StartAsync(cts.Token);
        await Task.Delay(200, cts.Token);

        await channel.Writer.WriteAsync(
            new StreamStarted { StreamId = "s1", OccurredAt = BaseTime }, cts.Token);

        // Wait for the started event to be forwarded so _streamLive is set.
        var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (!httpFactory.PostedKinds.Contains("rsc.stream.started") && DateTimeOffset.UtcNow < deadline)
            await Task.Delay(50, cts.Token);
        httpFactory.PostedKinds.Should().Contain("rsc.stream.started");

        // Shutdown while live → flush.
        await forwarder.StopAsync(CancellationToken.None);

        httpFactory.PostedKinds.Should().Contain("rsc.stream.ended");
        httpFactory.PostedBodies.Should().Contain(b => b.Contains("rsc.stream.ended") && b.Contains("shutdown"));

        channel.Writer.TryComplete();
        await broadcaster.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task EventForwarder_DoesNotFlush_OnShutdown_WhenNotLive()
    {
        // B1: no live stream (nothing forwarded / already ended) → StopAsync must NOT invent a
        // spurious rsc.stream.ended.
        var channel = Channel.CreateUnbounded<StreamEvent>(new UnboundedChannelOptions
        {
            SingleWriter = true,
            SingleReader = true
        });
        var broadcaster = new EventBroadcaster(channel.Reader, NullLogger<EventBroadcaster>.Instance);
        var forwarderOptions = Options.Create(new ForwarderOptions
        {
            Enabled = true,
            SentinelIngestUrl = "http://localhost:9999/ingest",
            MaxQueueSize = 10,
            MaxRetries = 0,
            RetryDelayMs = 1
        });
        var httpFactory = new CapturingHttpClientFactory();
        var forwarder = new EventForwarder(
            broadcaster, httpFactory, forwarderOptions, NullLogger<EventForwarder>.Instance);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await broadcaster.StartAsync(cts.Token);
        await forwarder.StartAsync(cts.Token);
        await Task.Delay(200, cts.Token);

        await forwarder.StopAsync(CancellationToken.None);

        httpFactory.PostedKinds.Should().NotContain("rsc.stream.ended");

        channel.Writer.TryComplete();
        await broadcaster.StopAsync(CancellationToken.None);
    }

    /// <summary>
    /// Capturing IHttpClientFactory — records each POSTed event's kind + raw body and returns 200,
    /// so the shutdown-flush (B1) can be asserted.
    /// </summary>
    private sealed class CapturingHttpClientFactory : IHttpClientFactory
    {
        public System.Collections.Concurrent.ConcurrentBag<string> PostedBodies { get; } = new();
        public System.Collections.Concurrent.ConcurrentBag<string> PostedKinds { get; } = new();

        public HttpClient CreateClient(string name) => new(new CapturingHandler(this));

        private sealed class CapturingHandler : HttpMessageHandler
        {
            private readonly CapturingHttpClientFactory _parent;
            public CapturingHandler(CapturingHttpClientFactory parent) => _parent = parent;

            protected override async Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
                _parent.PostedBodies.Add(body);
                var m = System.Text.RegularExpressions.Regex.Match(body, "\"kind\"\\s*:\\s*\"([^\"]+)\"");
                if (m.Success) _parent.PostedKinds.Add(m.Groups[1].Value);
                return new HttpResponseMessage(System.Net.HttpStatusCode.OK);
            }
        }
    }

    /// <summary>
    /// Stub IHttpClientFactory that creates clients pointing at a non-existent server
    /// and tracks the number of requests made.
    /// </summary>
    private sealed class StubHttpClientFactory : IHttpClientFactory
    {
        private int _requestCount;
        public int RequestCount => _requestCount;

        public HttpClient CreateClient(string name)
        {
            var handler = new TrackingHandler(this);
            return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(2) };
        }

        private sealed class TrackingHandler : HttpMessageHandler
        {
            private readonly StubHttpClientFactory _parent;
            public TrackingHandler(StubHttpClientFactory parent) => _parent = parent;

            protected override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Interlocked.Increment(ref _parent._requestCount);
                // Simulate Sentinel being down — connection refused.
                throw new HttpRequestException("Connection refused (stub)");
            }
        }
    }
}
