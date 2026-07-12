using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using RumbleStreamCompanion.Core.Interfaces;
using RumbleStreamCompanion.Core.Models.Chat;
using RumbleStreamCompanion.Services.Chat;

namespace RumbleStreamCompanion.Overlay;

/// <summary>
/// REST endpoints for the chat/games dashboard controls and overlay hydration
/// (<c>/api/chat/*</c>). Loopback-only by virtue of the binding — no auth, consistent with
/// the rest of the local API. camelCase JSON with string enums, like the dashboard endpoints.
/// </summary>
public static class ChatEndpointExtensions
{
    private static readonly JsonSerializerOptions ResponseOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public static IEndpointRouteBuilder MapChatEndpoints(this IEndpointRouteBuilder app)
    {
        // Hydration for the dashboard + game overlay on load / WS-reconnect.
        app.MapGet("/api/chat/state", (HttpContext ctx) =>
        {
            var games = ctx.RequestServices.GetRequiredService<IChatGameManager>();
            var poll = ctx.RequestServices.GetRequiredService<PollService>();
            var session = ctx.RequestServices.GetRequiredService<ISessionStore>();

            var state = games.CurrentState;
            return Results.Json(new
            {
                game = state,
                poll = poll.GetSnapshot(),
                hype = session.HypeCount,
                leaderboard = state.Leaderboard
            }, ResponseOptions);
        });

        // B.8.1: overlay state hydration so a mid-stream browser-source refresh recovers its
        // counters instead of zeroing them.
        app.MapGet("/api/overlay/state", (HttpContext ctx) =>
        {
            var session = ctx.RequestServices.GetRequiredService<ISessionStore>();
            var current = session.CurrentSession;
            var stats = session.GetCurrentStats();

            return Results.Json(new
            {
                isLive = session.HasActiveSession,
                title = current?.Title,
                currentViewers = stats?.CurrentViewers ?? 0,
                peakViewers = stats?.PeakViewers ?? 0,
                likes = current?.CurrentLikes ?? 0,
                followersGained = stats?.FollowersGained ?? 0,
                subscribersGained = stats?.SubscribersGained ?? 0,
                giftedSubsCount = stats?.GiftedSubsCount ?? 0,
                totalRantDollars = stats?.TotalRantDollars ?? 0m,
                startedAt = current?.StartedAt,
                hypeCount = session.HypeCount
            }, ResponseOptions);
        });

        app.MapPost("/api/chat/poll/start", async (HttpContext ctx, PollStartRequest body) =>
        {
            var poll = ctx.RequestServices.GetRequiredService<PollService>();
            var options = body.Options ?? [];
            var ok = await poll.StartAsync(body.Question ?? string.Empty, options, ctx.RequestAborted);
            return ok
                ? Results.Json(new { ok = true }, ResponseOptions)
                : Results.Json(new { ok = false, message = "Poll needs a question and 2-6 options, and none may be already active." },
                    ResponseOptions, statusCode: StatusCodes.Status400BadRequest);
        });

        app.MapPost("/api/chat/poll/end", async (HttpContext ctx) =>
        {
            var poll = ctx.RequestServices.GetRequiredService<PollService>();
            var result = await poll.EndAsync(ctx.RequestAborted);
            return result is null
                ? Results.Json(new { ok = false, message = "No active poll." }, ResponseOptions, statusCode: StatusCodes.Status404NotFound)
                : Results.Json(result, ResponseOptions);
        });

        app.MapPost("/api/chat/game/start", async (HttpContext ctx, GameStartRequest body) =>
        {
            var games = ctx.RequestServices.GetRequiredService<IChatGameManager>();
            if (!Enum.TryParse<GameType>(body.GameType, ignoreCase: true, out var gameType)
                || gameType == GameType.None)
            {
                return Results.Json(new { ok = false, message = "Unknown gameType." },
                    ResponseOptions, statusCode: StatusCodes.Status400BadRequest);
            }

            var ok = await games.StartGameAsync(gameType, "dashboard", body.Args, ctx.RequestAborted);
            return ok
                ? Results.Json(new { ok = true }, ResponseOptions)
                : Results.Json(new { ok = false, message = "Could not start game (disabled, or invalid prediction arguments)." },
                    ResponseOptions, statusCode: StatusCodes.Status400BadRequest);
        });

        app.MapPost("/api/chat/game/end", async (HttpContext ctx) =>
        {
            var games = ctx.RequestServices.GetRequiredService<IChatGameManager>();
            await games.EndCurrentGameAsync("ended from dashboard", ctx.RequestAborted);
            return Results.Json(new { ok = true }, ResponseOptions);
        });

        app.MapPost("/api/chat/game/resolve", async (HttpContext ctx, GameResolveRequest body) =>
        {
            var games = ctx.RequestServices.GetRequiredService<IChatGameManager>();
            var resolved = await games.ResolvePredictionAsync(body.Option, ctx.RequestAborted);
            return resolved
                ? Results.Json(new { ok = true }, ResponseOptions)
                : Results.Json(new { ok = false, message = "No active prediction to resolve." },
                    ResponseOptions, statusCode: StatusCodes.Status400BadRequest);
        });

        return app;
    }

    public sealed record PollStartRequest(string? Question, string[]? Options);
    public sealed record GameStartRequest(string? GameType, string? Args);
    public sealed record GameResolveRequest(int Option);
}
