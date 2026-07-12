using System.Threading.Channels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RumbleStreamCompanion.Core.Models.Events;

namespace RumbleStreamCompanion.Api;

/// <summary>
/// Go-live intent endpoint (contracts §8.4):
///   POST /api/golive — emits <c>rsc.golive.intent</c> through the event bus
///   so the EventForwarder can relay it to Sentinel for preflight triggering.
/// </summary>
public static class GoLiveEndpoints
{
    public static IEndpointRouteBuilder MapGoLiveEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/golive", PostGoLiveAsync);
        return app;
    }

    private static async Task<IResult> PostGoLiveAsync(
        ChannelWriter<StreamEvent> channelWriter,
        ILogger<GoLiveIntent> logger,
        CancellationToken ct)
    {
        var intent = new GoLiveIntent
        {
            OccurredAt = DateTimeOffset.UtcNow
        };

        await channelWriter.WriteAsync(intent, ct);

        logger.LogInformation("Go-live intent emitted at {Time}", intent.OccurredAt);

        return Results.Ok(new { status = "emitted", occurredAt = intent.OccurredAt });
    }
}
