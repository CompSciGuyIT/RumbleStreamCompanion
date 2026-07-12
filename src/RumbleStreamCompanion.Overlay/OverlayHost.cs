using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Core.Interfaces;
using RumbleStreamCompanion.Core.Models.Alerts;
using RumbleStreamCompanion.Core.Models.Chat;
using RumbleStreamCompanion.Core.Models.Diagnostics;
using RumbleStreamCompanion.Core.Models.Events;

namespace RumbleStreamCompanion.Overlay;

/// <summary>
/// Implements <see cref="IOverlayHost"/> by delegating event broadcast to <see cref="WebSocketHandler"/>.
/// Also provides the <see cref="MapOverlayEndpoints"/> extension method that wires up the
/// <c>/ws</c> WebSocket endpoint and static overlay page routes.
/// </summary>
public sealed class OverlayHost : IOverlayHost
{
    private readonly WebSocketHandler _webSocketHandler;
    private readonly ILogger<OverlayHost> _logger;

    public OverlayHost(
        WebSocketHandler webSocketHandler,
        ILogger<OverlayHost> logger)
    {
        _webSocketHandler = webSocketHandler;
        _logger = logger;
    }

    /// <summary>The number of currently connected WebSocket overlay/dashboard clients.</summary>
    public int ActiveClientCount => _webSocketHandler.ActiveClientCount;

    /// <inheritdoc />
    public async Task BroadcastAsync(StreamEvent streamEvent, CancellationToken cancellationToken)
    {
        await _webSocketHandler.BroadcastEventAsync(streamEvent, cancellationToken);
    }

    /// <inheritdoc />
    public async Task BroadcastAlertAsync(AlertAction action, CancellationToken cancellationToken)
    {
        // Shape (camelCased by the WS serializer):
        // { "type": "AlertTriggered",
        //   "payload": { "eventType", "priority", "overlayDurationMs", "event": <StreamEvent> } }
        var payload = new
        {
            eventType = action.RuleEventType,
            priority = action.Priority,
            overlayDurationMs = action.OverlayDurationMs,
            @event = action.TriggerEvent
        };

        await _webSocketHandler.BroadcastRawAsync("AlertTriggered", payload, cancellationToken);
    }

    /// <summary>
    /// Sends a <see cref="DiagnosticToast"/> to all connected dashboard clients via WebSocket.
    /// </summary>
    public async Task BroadcastToastAsync(DiagnosticToast toast, CancellationToken cancellationToken)
    {
        await _webSocketHandler.BroadcastToastAsync(toast, cancellationToken);
    }

    /// <inheritdoc />
    public async Task BroadcastRawAsync(string type, object payload, CancellationToken cancellationToken)
    {
        await _webSocketHandler.BroadcastRawAsync(type, payload, cancellationToken);
    }

    /// <inheritdoc />
    public async Task BroadcastCommandResponseAsync(CommandResponse response, CancellationToken cancellationToken)
    {
        await _webSocketHandler.BroadcastRawAsync("CommandResponse", response, cancellationToken);
    }

    /// <inheritdoc />
    public async Task BroadcastGameStateAsync(GameStateSnapshot state, CancellationToken cancellationToken)
    {
        await _webSocketHandler.BroadcastRawAsync("GameStateChanged", state, cancellationToken);
    }

    /// <inheritdoc />
    public async Task BroadcastPollStateAsync(PollSnapshot poll, CancellationToken cancellationToken)
    {
        await _webSocketHandler.BroadcastRawAsync("PollStateChanged", poll, cancellationToken);
    }

    /// <inheritdoc />
    public async Task BroadcastHypeAsync(int hypeCount, CancellationToken cancellationToken)
    {
        await _webSocketHandler.BroadcastRawAsync("HypeChanged", new { count = hypeCount }, cancellationToken);
    }
}

/// <summary>
/// Extension methods for registering overlay endpoints on the ASP.NET Core application.
/// </summary>
public static class OverlayEndpointExtensions
{
    /// <summary>
    /// Maps the <c>/ws</c> WebSocket endpoint for real-time overlay and dashboard push.
    /// Call this after <c>app.UseWebSockets()</c> in the middleware pipeline.
    /// </summary>
    public static WebApplication MapOverlayEndpoints(this WebApplication app)
    {
        app.Map("/ws", async (
            HttpContext context,
            WebSocketHandler handler,
            IOptionsMonitor<OverlayOptions> options,
            ILoggerFactory loggerFactory,
            CancellationToken ct) =>
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsync("WebSocket connections only.", ct);
                return;
            }

            // Use IOptionsMonitor so AllowedOrigins edits apply without a restart (A.6.2).
            var overlayOpts = options.CurrentValue;
            var logger = loggerFactory.CreateLogger("OverlayHost.Ws");

            // A.6.2: Origin allow-list. Absent Origin → accept (OBS browser sources / non-browser
            // clients often send none). Present → accept only if it matches an AllowedOrigins entry
            // or its host is loopback (any port); otherwise 403 without upgrading.
            var origin = context.Request.Headers.Origin.ToString();
            if (!string.IsNullOrEmpty(origin) && !IsOriginAllowed(origin, overlayOpts.AllowedOrigins))
            {
                logger.LogWarning("Rejected /ws upgrade — disallowed Origin: {Origin}", origin);
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsync("Origin not allowed.", ct);
                return;
            }

            // v0.5 token check — composes WITH the Origin check above: a non-loopback
            // connection still needs ?token= when tailnet binding is active, regardless of
            // the Origin outcome (contracts §7.2, D3).
            if (overlayOpts.BindTailnet
                && !string.IsNullOrWhiteSpace(overlayOpts.WebSocketToken)
                && !IsLoopback(context.Connection.RemoteIpAddress))
            {
                var queryToken = context.Request.Query["token"].ToString();
                if (!string.Equals(queryToken, overlayOpts.WebSocketToken, StringComparison.Ordinal))
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    await context.Response.WriteAsync("Valid ?token= query parameter required.", ct);
                    return;
                }
            }

            var webSocket = await context.WebSockets.AcceptWebSocketAsync();
            await handler.HandleAsync(webSocket, ct);
        });

        return app;
    }

    private static bool IsLoopback(IPAddress? address)
    {
        if (address is null) return false;
        return IPAddress.IsLoopback(address);
    }

    /// <summary>
    /// True if <paramref name="origin"/> case-insensitively equals a configured allowed
    /// origin, or its host is a loopback host (127.0.0.1 / localhost, any port) — loopback
    /// overlay pages must always work even if the origin list omits the current port.
    /// </summary>
    private static bool IsOriginAllowed(string origin, IReadOnlyList<string> allowedOrigins)
    {
        foreach (var allowed in allowedOrigins)
        {
            if (string.Equals(origin, allowed, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        if (Uri.TryCreate(origin, UriKind.Absolute, out var uri))
        {
            if (IPAddress.TryParse(uri.Host, out var ip) && IPAddress.IsLoopback(ip))
                return true;
            if (string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
