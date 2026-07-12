using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RumbleStreamCompanion.Core.Interfaces;

namespace RumbleStreamCompanion.Api;

/// <summary>
/// External overlay API endpoint (contracts §8.2):
///   POST /api/external/overlay — accepts {template, payload, durationMs} and broadcasts
///   via the existing /ws WebSocket using the existing envelope.
/// Protected by <see cref="RumbleStreamCompanion.Overlay.ExternalApiAuthMiddleware"/>.
/// </summary>
public static class ExternalOverlayEndpoints
{
    /// <summary>Known template names. Unknown template → 400, never a broken overlay.</summary>
    private static readonly HashSet<string> KnownTemplates = new(StringComparer.OrdinalIgnoreCase)
    {
        "info",
        "alert",
        "image"
    };

    /// <summary>Maximum serialized payload size in bytes (contracts §4: ≤4KB).</summary>
    private const int MaxPayloadBytes = 4096;

    public static IEndpointRouteBuilder MapExternalOverlayEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/external/overlay", PostOverlayAsync);
        return app;
    }

    private static async Task<IResult> PostOverlayAsync(
        HttpContext context,
        IOverlayHost overlayHost,
        ILogger<ExternalOverlayRequest> logger,
        CancellationToken ct)
    {
        ExternalOverlayRequest? request;
        try
        {
            request = await context.Request.ReadFromJsonAsync<ExternalOverlayRequest>(ct);
        }
        catch (JsonException)
        {
            return Results.BadRequest(new { error = "Invalid JSON body." });
        }

        if (request is null)
            return Results.BadRequest(new { error = "Request body is required." });

        // Validate template.
        if (string.IsNullOrWhiteSpace(request.Template))
            return Results.BadRequest(new { error = "Template is required." });

        if (!KnownTemplates.Contains(request.Template))
            return Results.BadRequest(new { error = $"Unknown template '{request.Template}'. Known templates: {string.Join(", ", KnownTemplates)}." });

        // Validate durationMs.
        if (request.DurationMs <= 0)
            return Results.BadRequest(new { error = "DurationMs must be greater than zero." });

        // Validate payload size (contracts §4: ≤4KB).
        if (request.Payload is not null)
        {
            var payloadJson = request.Payload.ToJsonString();
            if (payloadJson.Length > MaxPayloadBytes)
                return Results.BadRequest(new { error = $"Payload exceeds maximum size of {MaxPayloadBytes} bytes." });
        }

        var broadcastPayload = new
        {
            template = request.Template,
            payload = request.Payload,
            durationMs = request.DurationMs
        };

        await overlayHost.BroadcastRawAsync("ExternalOverlay", broadcastPayload, ct);

        logger.LogInformation(
            "External overlay broadcast: template={Template}, durationMs={DurationMs}",
            request.Template, request.DurationMs);

        return Results.Accepted();
    }
}

/// <summary>
/// Request body for <c>POST /api/external/overlay</c>.
/// </summary>
internal sealed class ExternalOverlayRequest
{
    public string Template { get; set; } = string.Empty;
    public JsonObject? Payload { get; set; }
    public int DurationMs { get; set; }
}
