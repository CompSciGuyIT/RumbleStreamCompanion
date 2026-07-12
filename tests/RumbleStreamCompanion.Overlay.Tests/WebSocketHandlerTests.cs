using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using NSubstitute;
using FluentAssertions;
using RumbleStreamCompanion.Core.Models.Chat;
using RumbleStreamCompanion.Core.Models.Diagnostics;
using RumbleStreamCompanion.Core.Models.Events;
using RumbleStreamCompanion.Overlay;

namespace RumbleStreamCompanion.Overlay.Tests;

public class WebSocketHandlerTests
{
    private readonly WebSocketHandler _handler;
    private readonly ILogger<WebSocketHandler> _logger;

    public WebSocketHandlerTests()
    {
        _logger = Substitute.For<ILogger<WebSocketHandler>>();
        _handler = new WebSocketHandler(_logger);
    }

    [Fact]
    public void ActiveClientCount_InitiallyZero()
    {
        _handler.ActiveClientCount.Should().Be(0);
    }

    [Fact]
    public async Task HandleAsync_AcceptsConnectionAndTracksClient()
    {
        // Use a fake WebSocket that immediately sends a Close frame.
        var ws = new FakeWebSocket(closeImmediately: true);
        var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        await _handler.HandleAsync(ws, cts.Token);

        // After the client disconnects, count should be back to zero.
        _handler.ActiveClientCount.Should().Be(0);
    }

    [Fact]
    public async Task BroadcastEventAsync_NoClientsConnected_DoesNotThrow()
    {
        var follower = new FollowerAdded
        {
            Username = "alice",
            OccurredAt = DateTimeOffset.UtcNow
        };

        var act = async () => await _handler.BroadcastEventAsync(follower, CancellationToken.None);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task BroadcastEventAsync_SendsEnvelopeToConnectedClient()
    {
        var ws = new FakeWebSocket(closeImmediately: false);
        var handleCts = new CancellationTokenSource();

        // Start the HandleAsync in the background so the client is registered.
        var handleTask = _handler.HandleAsync(ws, handleCts.Token);

        // Give the handler a moment to register the client.
        await Task.Delay(50);
        _handler.ActiveClientCount.Should().Be(1);

        // Broadcast an event.
        var follower = new FollowerAdded
        {
            Username = "bob",
            OccurredAt = DateTimeOffset.UtcNow
        };

        await _handler.BroadcastEventAsync(follower, CancellationToken.None);

        // Verify the sent message.
        ws.SentMessages.Should().HaveCount(1);
        var json = ws.SentMessages[0];
        using var doc = JsonDocument.Parse(json);
        doc.RootElement.GetProperty("type").GetString().Should().Be("FollowerAdded");
        doc.RootElement.GetProperty("payload").GetProperty("username").GetString().Should().Be("bob");

        // Disconnect.
        handleCts.Cancel();
        try { await handleTask; } catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task BroadcastToastAsync_SendsDiagnosticToastEnvelope()
    {
        var ws = new FakeWebSocket(closeImmediately: false);
        var handleCts = new CancellationTokenSource();

        var handleTask = _handler.HandleAsync(ws, handleCts.Token);
        await Task.Delay(50);

        var toast = new DiagnosticToast
        {
            Severity = DiagnosticSeverity.Warning,
            Title = "Schema change",
            Message = "Field removed: followers.extra_field",
            AutoDismissSeconds = 15,
            Id = "toast-001"
        };

        await _handler.BroadcastToastAsync(toast, CancellationToken.None);

        ws.SentMessages.Should().HaveCount(1);
        using var doc = JsonDocument.Parse(ws.SentMessages[0]);
        doc.RootElement.GetProperty("type").GetString().Should().Be("DiagnosticToast");
        doc.RootElement.GetProperty("payload").GetProperty("title").GetString().Should().Be("Schema change");
        doc.RootElement.GetProperty("payload").GetProperty("severity").GetString().Should().Be("warning");

        handleCts.Cancel();
        try { await handleTask; } catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task BroadcastEventAsync_RemovesDisconnectedClients()
    {
        // Connect two clients: one stays open, one is already closed.
        var wsAlive = new FakeWebSocket(closeImmediately: false);
        var wsDead = new FakeWebSocket(closeImmediately: false);

        var cts1 = new CancellationTokenSource();
        var cts2 = new CancellationTokenSource();

        var t1 = _handler.HandleAsync(wsAlive, cts1.Token);
        var t2 = _handler.HandleAsync(wsDead, cts2.Token);
        await Task.Delay(50);

        _handler.ActiveClientCount.Should().Be(2);

        // Force the second WebSocket to appear closed.
        wsDead.ForceState(WebSocketState.Closed);

        var follower = new FollowerAdded
        {
            Username = "cleanup",
            OccurredAt = DateTimeOffset.UtcNow
        };

        await _handler.BroadcastEventAsync(follower, CancellationToken.None);

        // The dead client should have been removed.
        _handler.ActiveClientCount.Should().Be(1);

        // The alive client received the message.
        wsAlive.SentMessages.Should().HaveCount(1);
        wsDead.SentMessages.Should().BeEmpty();

        cts1.Cancel();
        cts2.Cancel();
        try { await t1; } catch { }
        try { await t2; } catch { }
    }

    [Fact]
    public async Task BroadcastEventAsync_CamelCaseNamingApplied()
    {
        var ws = new FakeWebSocket(closeImmediately: false);
        var handleCts = new CancellationTokenSource();
        var handleTask = _handler.HandleAsync(ws, handleCts.Token);
        await Task.Delay(50);

        var rant = new RantReceived
        {
            Username = "charlie",
            AmountCents = 500,
            AmountDollars = 5.00m,
            Message = "Great stream!",
            OccurredAt = DateTimeOffset.UtcNow
        };

        await _handler.BroadcastEventAsync(rant, CancellationToken.None);

        ws.SentMessages.Should().HaveCount(1);
        using var doc = JsonDocument.Parse(ws.SentMessages[0]);

        // Verify camelCase: "amountCents" not "AmountCents".
        doc.RootElement.GetProperty("payload").GetProperty("amountCents").GetInt32().Should().Be(500);
        doc.RootElement.GetProperty("payload").GetProperty("amountDollars").GetDecimal().Should().Be(5.00m);

        handleCts.Cancel();
        try { await handleTask; } catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Broadcast_GameStateSnapshot_SerializesEnumsAsCamelCaseStrings()
    {
        var ws = new FakeWebSocket(closeImmediately: false);
        var handleCts = new CancellationTokenSource();
        var handleTask = _handler.HandleAsync(ws, handleCts.Token);
        await Task.Delay(50);

        var snapshot = new GameStateSnapshot
        {
            GameType = GameType.WordScramble,
            Phase = GamePhase.Running,
            Prompt = "Unscramble: MSTRAE"
        };
        await _handler.BroadcastRawAsync("GameStateChanged", snapshot, CancellationToken.None);

        ws.SentMessages.Should().HaveCount(1);
        using var doc = JsonDocument.Parse(ws.SentMessages[0]);
        doc.RootElement.GetProperty("type").GetString().Should().Be("GameStateChanged");
        var payload = doc.RootElement.GetProperty("payload");
        payload.GetProperty("gameType").GetString().Should().Be("wordScramble");
        payload.GetProperty("phase").GetString().Should().Be("running");

        handleCts.Cancel();
        try { await handleTask; } catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task Broadcast_ConcurrentSends_AreSerializedPerSocket()
    {
        // A.5: two producers hammer the same socket concurrently. The per-socket send gate
        // must serialize them — SendAsync must never overlap on one socket (a protocol
        // violation that aborts the connection).
        var ws = new ConcurrencyTrackingWebSocket();
        var handleCts = new CancellationTokenSource();
        var handleTask = _handler.HandleAsync(ws, handleCts.Token);
        await Task.Delay(50);
        _handler.ActiveClientCount.Should().Be(1);

        async Task Blast()
        {
            for (var i = 0; i < 100; i++)
                await _handler.BroadcastRawAsync("Ping", new { n = i }, CancellationToken.None);
        }

        await Task.WhenAll(Blast(), Blast());

        ws.MaxConcurrentSends.Should().Be(1, "the send gate must serialize sends on one socket");
        ws.TotalSends.Should().Be(200);

        handleCts.Cancel();
        try { await handleTask; } catch (OperationCanceledException) { }
    }

    // ── FakeWebSocket ────────────────────────────────────────────────

    /// <summary>
    /// A minimal <see cref="WebSocket"/> implementation for unit testing.
    /// Tracks sent messages and can simulate client disconnect.
    /// </summary>
    private sealed class FakeWebSocket : WebSocket
    {
        private readonly bool _closeImmediately;
        private WebSocketState _state = WebSocketState.Open;
        private readonly SemaphoreSlim _receiveGate = new(0, 1);

        public List<string> SentMessages { get; } = [];

        public FakeWebSocket(bool closeImmediately)
        {
            _closeImmediately = closeImmediately;
        }

        public override WebSocketState State => _state;
        public override WebSocketCloseStatus? CloseStatus => _state == WebSocketState.Closed
            ? WebSocketCloseStatus.NormalClosure
            : null;
        public override string? CloseStatusDescription => null;
        public override string? SubProtocol => null;

        public void ForceState(WebSocketState state) => _state = state;

        public override Task<WebSocketReceiveResult> ReceiveAsync(
            ArraySegment<byte> buffer, CancellationToken cancellationToken)
        {
            if (_closeImmediately)
            {
                _state = WebSocketState.CloseReceived;
                return Task.FromResult(new WebSocketReceiveResult(
                    0, WebSocketMessageType.Close, true,
                    WebSocketCloseStatus.NormalClosure, "Client closing"));
            }

            // Block until cancelled (simulates a client that stays connected silently).
            return Task.Delay(Timeout.Infinite, cancellationToken)
                .ContinueWith<WebSocketReceiveResult>(_ =>
                    throw new OperationCanceledException(cancellationToken),
                    cancellationToken);
        }

        public override Task SendAsync(
            ArraySegment<byte> buffer, WebSocketMessageType messageType,
            bool endOfMessage, CancellationToken cancellationToken)
        {
            if (_state != WebSocketState.Open)
                throw new WebSocketException("WebSocket is not open.");

            var text = Encoding.UTF8.GetString(buffer.Array!, buffer.Offset, buffer.Count);
            SentMessages.Add(text);
            return Task.CompletedTask;
        }

        public override Task CloseAsync(
            WebSocketCloseStatus closeStatus, string? statusDescription,
            CancellationToken cancellationToken)
        {
            _state = WebSocketState.Closed;
            return Task.CompletedTask;
        }

        public override Task CloseOutputAsync(
            WebSocketCloseStatus closeStatus, string? statusDescription,
            CancellationToken cancellationToken)
        {
            _state = WebSocketState.CloseSent;
            return Task.CompletedTask;
        }

        public override void Abort()
        {
            _state = WebSocketState.Aborted;
        }

        public override void Dispose() { }
    }

    /// <summary>
    /// A fake socket whose <see cref="SendAsync"/> has a real await point and tracks the
    /// maximum number of overlapping sends observed, so a missing per-socket gate would
    /// surface as <see cref="MaxConcurrentSends"/> &gt; 1.
    /// </summary>
    private sealed class ConcurrencyTrackingWebSocket : WebSocket
    {
        private int _current;
        private int _max;
        private int _total;
        private readonly Lock _lock = new();

        public int MaxConcurrentSends { get { lock (_lock) { return _max; } } }
        public int TotalSends { get { lock (_lock) { return _total; } } }

        public override async Task SendAsync(
            ArraySegment<byte> buffer, WebSocketMessageType messageType,
            bool endOfMessage, CancellationToken cancellationToken)
        {
            lock (_lock)
            {
                _current++;
                _total++;
                if (_current > _max) _max = _current;
            }

            // Real await point so overlapping sends would actually overlap without the gate.
            await Task.Delay(1, cancellationToken);

            lock (_lock)
            {
                _current--;
            }
        }

        public override WebSocketState State => WebSocketState.Open;
        public override WebSocketCloseStatus? CloseStatus => null;
        public override string? CloseStatusDescription => null;
        public override string? SubProtocol => null;

        public override Task<WebSocketReceiveResult> ReceiveAsync(
            ArraySegment<byte> buffer, CancellationToken cancellationToken)
            => Task.Delay(Timeout.Infinite, cancellationToken)
                .ContinueWith<WebSocketReceiveResult>(
                    _ => throw new OperationCanceledException(cancellationToken), cancellationToken);

        public override Task CloseAsync(WebSocketCloseStatus s, string? d, CancellationToken ct) => Task.CompletedTask;
        public override Task CloseOutputAsync(WebSocketCloseStatus s, string? d, CancellationToken ct) => Task.CompletedTask;
        public override void Abort() { }
        public override void Dispose() { }
    }
}
