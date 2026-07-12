using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Core.Models.Events;

namespace RumbleStreamCompanion.Services.EventBus;

/// <summary>
/// Optional hosted service (contracts §8.1) that subscribes to the in-process
/// <see cref="EventBroadcaster"/> fan-out and POSTs <see cref="EcosystemEvent"/> v1
/// payloads to the Sentinel ingest endpoint. Fire-and-forget with a bounded retry
/// queue — RSC must never block, slow, or crash because Sentinel is down.
/// </summary>
public sealed class EventForwarder : BackgroundService
{
    private readonly ChannelReader<StreamEvent> _reader;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IOptions<ForwarderOptions> _options;
    private readonly ILogger<EventForwarder> _logger;

    // Bounded send queue — drops oldest when full.
    private readonly Channel<EcosystemEvent> _sendQueue;

    // Chat rate sampling state.
    private int _chatMessageCount;
    private DateTimeOffset _lastChatRateEmit = DateTimeOffset.UtcNow;

    // Whether a stream is currently live, per the events we've forwarded (B1). Toggled on
    // StreamStarted/StreamEnded so a host shutdown mid-stream can flush a final
    // rsc.stream.ended — the belt to Sentinel's A1 stale-decay of the STREAMING vote.
    private volatile bool _streamLive;

    /// <summary>Maps StreamEvent concrete types to ecosystem event kinds.</summary>
    private static readonly Dictionary<Type, string> KindMap = new()
    {
        [typeof(StreamStarted)] = "rsc.stream.started",
        [typeof(StreamEnded)] = "rsc.stream.ended",
        [typeof(FollowerAdded)] = "rsc.follower.added",
        [typeof(RantReceived)] = "rsc.rant",
        [typeof(GoLiveIntent)] = "rsc.golive.intent",
    };

    public EventForwarder(
        EventBroadcaster broadcaster,
        IHttpClientFactory httpClientFactory,
        IOptions<ForwarderOptions> options,
        ILogger<EventForwarder> logger)
    {
        // Constructor-time subscription (A.1.6 ordering rule) — the forwarder is a
        // broadcaster consumer like OverlayFanoutService/AlertEvaluationService and is
        // registered before EventBroadcaster so it attaches before the drain loop starts.
        _reader = broadcaster.Subscribe();
        _httpClientFactory = httpClientFactory;
        _options = options;
        _logger = logger;

        var queueOptions = new BoundedChannelOptions(options.Value.MaxQueueSize)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        };
        _sendQueue = Channel.CreateBounded<EcosystemEvent>(queueOptions);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "EventForwarder started — target: {Url}", _options.Value.SentinelIngestUrl);

        // Run the sender loop concurrently.
        var senderTask = Task.Run(() => SendLoopAsync(stoppingToken), stoppingToken);

        try
        {
            await foreach (var streamEvent in _reader.ReadAllAsync(stoppingToken))
            {
                await ProcessEventAsync(streamEvent);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "EventForwarder event loop encountered an unexpected error");
        }
        finally
        {
            _sendQueue.Writer.TryComplete();
            await senderTask;
            _logger.LogInformation("EventForwarder stopped");
        }
    }

    private async Task ProcessEventAsync(StreamEvent streamEvent)
    {
        // Chat rate sampling: count messages, emit rate event periodically.
        if (streamEvent is ChatMessageReceived)
        {
            Interlocked.Increment(ref _chatMessageCount);
            await TryEmitChatRateAsync();
            return;
        }

        if (!KindMap.TryGetValue(streamEvent.GetType(), out var kind))
            return;

        // Track live state for the graceful-shutdown flush (B1).
        if (streamEvent is StreamStarted) _streamLive = true;
        else if (streamEvent is StreamEnded) _streamLive = false;

        var ecosystemEvent = MapToEcosystemEvent(streamEvent, kind);
        EnqueueEvent(ecosystemEvent);
    }

    /// <summary>
    /// On host shutdown while a stream is still live — i.e. no <c>rsc.stream.ended</c> was ever
    /// forwarded (an ungraceful upstream stop, host power-off, etc.) — flush ONE best-effort
    /// <c>rsc.stream.ended</c> straight to Sentinel so presence doesn't hang on STREAMING
    /// (contracts B1; the belt to Sentinel's A1 stale-decay). Strictly bounded (≤2 s, no retries)
    /// and fully swallowed: shutdown must never be delayed beyond the budget or faulted because
    /// Sentinel is slow or down. Posts directly, NOT via the send queue, which is already draining
    /// in <see cref="ExecuteAsync"/>'s finally by the time StopAsync runs.
    /// </summary>
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_streamLive)
        {
            _streamLive = false;
            try
            {
                await FlushStreamEndedAsync();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "EventForwarder shutdown flush of rsc.stream.ended failed (ignored)");
            }
        }

        await base.StopAsync(cancellationToken);
    }

    private async Task FlushStreamEndedAsync()
    {
        var opts = _options.Value;
        var ecosystemEvent = new EcosystemEvent
        {
            Id = GenerateUlid(),
            Ts = DateTimeOffset.UtcNow.ToString("O"),
            Kind = "rsc.stream.ended",
            // Marked so a consumer/audit can tell this end was synthesized on shutdown, not observed.
            Payload = new { reason = "shutdown" }
        };

        // Hard 2 s budget: cancels the request itself, so a hung Sentinel can't delay shutdown.
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));

        using var client = _httpClientFactory.CreateClient("EventForwarder");
        client.Timeout = TimeSpan.FromSeconds(2);

        if (!string.IsNullOrWhiteSpace(opts.SentinelBearerToken))
        {
            client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", opts.SentinelBearerToken);
        }

        var response = await client.PostAsJsonAsync(opts.SentinelIngestUrl, ecosystemEvent, cts.Token);
        if (response.IsSuccessStatusCode)
            _logger.LogInformation("EventForwarder flushed a final rsc.stream.ended on shutdown");
        else
            _logger.LogWarning(
                "EventForwarder shutdown flush returned {StatusCode}", (int)response.StatusCode);
    }

    private async Task TryEmitChatRateAsync()
    {
        var opts = _options.Value;
        var now = DateTimeOffset.UtcNow;
        var elapsed = now - _lastChatRateEmit;

        if (elapsed.TotalSeconds < opts.ChatRateSampleIntervalSeconds)
            return;

        var count = Interlocked.Exchange(ref _chatMessageCount, 0);
        _lastChatRateEmit = now;

        if (count <= 0)
            return;

        var ecosystemEvent = new EcosystemEvent
        {
            Id = GenerateUlid(),
            Ts = now.ToString("O"),
            Kind = "rsc.chat.rate",
            Payload = new
            {
                messagesPerInterval = count,
                intervalSeconds = opts.ChatRateSampleIntervalSeconds
            }
        };

        EnqueueEvent(ecosystemEvent);
        await Task.CompletedTask;
    }

    private void EnqueueEvent(EcosystemEvent ecosystemEvent)
    {
        if (!_sendQueue.Writer.TryWrite(ecosystemEvent))
        {
            _logger.LogWarning(
                "EventForwarder send queue full — oldest event dropped for kind {Kind}",
                ecosystemEvent.Kind);
        }
    }

    private async Task SendLoopAsync(CancellationToken stoppingToken)
    {
        var opts = _options.Value;

        try
        {
            await foreach (var ecosystemEvent in _sendQueue.Reader.ReadAllAsync(stoppingToken))
            {
                await SendWithRetryAsync(ecosystemEvent, opts, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }

    private async Task SendWithRetryAsync(
        EcosystemEvent ecosystemEvent,
        ForwarderOptions opts,
        CancellationToken ct)
    {
        for (var attempt = 0; attempt <= opts.MaxRetries; attempt++)
        {
            try
            {
                using var client = _httpClientFactory.CreateClient("EventForwarder");
                client.Timeout = TimeSpan.FromSeconds(10);

                if (!string.IsNullOrWhiteSpace(opts.SentinelBearerToken))
                {
                    client.DefaultRequestHeaders.Authorization =
                        new AuthenticationHeaderValue("Bearer", opts.SentinelBearerToken);
                }

                var response = await client.PostAsJsonAsync(
                    opts.SentinelIngestUrl, ecosystemEvent, ct);

                if (response.IsSuccessStatusCode)
                {
                    _logger.LogDebug("Forwarded {Kind} to Sentinel", ecosystemEvent.Kind);
                    return;
                }

                _logger.LogWarning(
                    "Sentinel ingest returned {StatusCode} for {Kind} (attempt {Attempt}/{Max})",
                    (int)response.StatusCode, ecosystemEvent.Kind, attempt + 1, opts.MaxRetries + 1);
            }
            catch (HttpRequestException ex)
            {
                _logger.LogWarning(ex,
                    "Sentinel ingest unreachable for {Kind} (attempt {Attempt}/{Max})",
                    ecosystemEvent.Kind, attempt + 1, opts.MaxRetries + 1);
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                _logger.LogWarning(
                    "Sentinel ingest timed out for {Kind} (attempt {Attempt}/{Max})",
                    ecosystemEvent.Kind, attempt + 1, opts.MaxRetries + 1);
            }

            if (attempt < opts.MaxRetries)
            {
                try
                {
                    await Task.Delay(opts.RetryDelayMs, ct);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }

        _logger.LogError(
            "EventForwarder dropped {Kind} after {MaxRetries} retries",
            ecosystemEvent.Kind, opts.MaxRetries);
    }

    private static EcosystemEvent MapToEcosystemEvent(StreamEvent streamEvent, string kind)
    {
        return new EcosystemEvent
        {
            Id = GenerateUlid(),
            Ts = streamEvent.OccurredAt.ToString("O"),
            Kind = kind,
            Payload = streamEvent
        };
    }

    /// <summary>
    /// Generates a ULID-like identifier: 10 chars of millisecond timestamp (base32) +
    /// 16 chars of randomness (base32), giving lexicographic time-ordering.
    /// </summary>
    internal static string GenerateUlid()
    {
        const string encoding = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
        var ms = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        Span<char> result = stackalloc char[26];

        // Encode 48-bit timestamp in first 10 chars (big-endian base32).
        for (var i = 9; i >= 0; i--)
        {
            result[i] = encoding[(int)(ms & 0x1F)];
            ms >>= 5;
        }

        // Encode 80 bits of randomness in last 16 chars.
        Span<byte> randomBytes = stackalloc byte[10];
        RandomNumberGenerator.Fill(randomBytes);
        var bitIndex = 0;
        for (var i = 0; i < 16; i++)
        {
            var byteOffset = bitIndex / 8;
            var bitOffset = bitIndex % 8;

            int value;
            if (bitOffset <= 3)
            {
                value = (randomBytes[byteOffset] >> (3 - bitOffset)) & 0x1F;
            }
            else
            {
                value = (randomBytes[byteOffset] << (bitOffset - 3)) & 0x1F;
                if (byteOffset + 1 < randomBytes.Length)
                    value |= randomBytes[byteOffset + 1] >> (11 - bitOffset);
            }

            result[10 + i] = encoding[value];
            bitIndex += 5;
        }

        return new string(result);
    }
}
