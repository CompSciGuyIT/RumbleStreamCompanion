using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using RumbleStreamCompanion.Core.Models.Diagnostics;
using RumbleStreamCompanion.Core.Models.Events;

namespace RumbleStreamCompanion.Overlay;

/// <summary>
/// Manages WebSocket client connections for the overlay and dashboard.
/// Handles upgrade, tracks connected clients, and broadcasts serialized events to all.
///
/// A.5: sends on a single socket are serialized by a per-connection <see cref="SemaphoreSlim"/>
/// send gate. WebSocket forbids overlapping <c>SendAsync</c> calls on one socket, and with the
/// pipeline reconnected (A.1) several producers — overlay fan-out, alerts, chat commands, games,
/// the external overlay API — can broadcast concurrently. Without the gate those overlap and
/// abort the connection.
/// </summary>
public sealed class WebSocketHandler
{
    private readonly ConcurrentDictionary<string, ClientConnection> _clients = new();
    private readonly ILogger<WebSocketHandler> _logger;

    private static readonly JsonSerializerOptions SerializeOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public WebSocketHandler(ILogger<WebSocketHandler> logger)
    {
        _logger = logger;
    }

    /// <summary>The number of currently connected WebSocket clients.</summary>
    public int ActiveClientCount => _clients.Count;

    /// <summary>
    /// Accepts a WebSocket connection and keeps it alive until the client disconnects.
    /// </summary>
    public async Task HandleAsync(WebSocket webSocket, CancellationToken cancellationToken)
    {
        var clientId = Guid.NewGuid().ToString("N");
        var connection = new ClientConnection(webSocket, new SemaphoreSlim(1, 1));
        _clients.TryAdd(clientId, connection);
        _logger.LogInformation("WebSocket client connected: {ClientId}. Total: {Count}",
            clientId, _clients.Count);

        try
        {
            // Keep the connection alive by reading (we don't expect inbound messages,
            // but we need to detect disconnection).
            var buffer = new byte[1024];
            while (webSocket.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
            {
                var result = await webSocket.ReceiveAsync(
                    new ArraySegment<byte>(buffer), cancellationToken);

                if (result.MessageType == WebSocketMessageType.Close)
                {
                    await webSocket.CloseAsync(
                        WebSocketCloseStatus.NormalClosure,
                        "Client disconnected",
                        CancellationToken.None);
                    break;
                }
            }
        }
        catch (WebSocketException)
        {
            // Client disconnected abruptly — normal for browser tab close.
        }
        catch (OperationCanceledException)
        {
            // Server shutting down.
        }
        finally
        {
            RemoveClient(clientId);
            _logger.LogInformation("WebSocket client disconnected: {ClientId}. Total: {Count}",
                clientId, _clients.Count);

            if (webSocket.State != WebSocketState.Closed && webSocket.State != WebSocketState.Aborted)
            {
                try
                {
                    await webSocket.CloseAsync(
                        WebSocketCloseStatus.NormalClosure,
                        "Server closing connection",
                        CancellationToken.None);
                }
                catch
                {
                    // Best effort — ignore if close fails.
                }
            }
        }
    }

    /// <summary>
    /// Serializes the <paramref name="streamEvent"/> and sends it to all connected clients.
    /// </summary>
    public Task BroadcastEventAsync(StreamEvent streamEvent, CancellationToken cancellationToken)
        => BroadcastEnvelopeAsync(streamEvent.GetType().Name, streamEvent, cancellationToken);

    /// <summary>
    /// Sends a <see cref="DiagnosticToast"/> to all connected dashboard clients.
    /// </summary>
    public Task BroadcastToastAsync(DiagnosticToast toast, CancellationToken cancellationToken)
        => BroadcastEnvelopeAsync("DiagnosticToast", toast, cancellationToken);

    /// <summary>
    /// Serializes an arbitrary <paramref name="type"/> + <paramref name="payload"/> pair
    /// and sends it to all connected clients using the standard envelope format.
    /// Used by the external overlay API and the alert/chat/game broadcasts.
    /// </summary>
    public Task BroadcastRawAsync(string type, object payload, CancellationToken cancellationToken)
        => BroadcastEnvelopeAsync(type, payload, cancellationToken);

    /// <summary>
    /// Serializes the envelope once and fans it out to every client, serializing sends on
    /// each socket via its <see cref="ClientConnection.SendGate"/>. Dead clients are removed.
    /// </summary>
    private async Task BroadcastEnvelopeAsync(string type, object payload, CancellationToken cancellationToken)
    {
        if (_clients.IsEmpty)
            return;

        var envelope = new WebSocketMessage { Type = type, Payload = payload };
        var json = JsonSerializer.Serialize(envelope, SerializeOptions);
        var bytes = Encoding.UTF8.GetBytes(json);

        List<string>? deadClients = null;

        foreach (var (clientId, conn) in _clients)
        {
            if (conn.Socket.State != WebSocketState.Open)
            {
                (deadClients ??= []).Add(clientId);
                continue;
            }

            try
            {
                await conn.SendGate.WaitAsync(cancellationToken);
                try
                {
                    // A fresh ArraySegment per send so concurrent broadcasts never share
                    // reader state on the same buffer.
                    await conn.Socket.SendAsync(
                        new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, cancellationToken);
                }
                finally
                {
                    conn.SendGate.Release();
                }
            }
            catch (WebSocketException)
            {
                (deadClients ??= []).Add(clientId);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        if (deadClients is not null)
        {
            foreach (var clientId in deadClients)
            {
                RemoveClient(clientId);
            }
        }
    }

    private void RemoveClient(string clientId)
    {
        if (_clients.TryRemove(clientId, out var conn))
        {
            conn.SendGate.Dispose();
        }
    }

    /// <summary>A connected client: its socket plus a gate that serializes sends on it.</summary>
    private sealed record ClientConnection(WebSocket Socket, SemaphoreSlim SendGate);

    /// <summary>
    /// Envelope for all WebSocket messages. The <c>type</c> field allows the client
    /// to route each message to the appropriate handler.
    /// </summary>
    private sealed class WebSocketMessage
    {
        public string Type { get; init; } = string.Empty;
        public object Payload { get; init; } = new();
    }
}
