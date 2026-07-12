using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Core.Interfaces;
using RumbleStreamCompanion.Core.Models.Diagnostics;
using RumbleStreamCompanion.Core.Models.Session;
using RumbleStreamCompanion.Services;

namespace RumbleStreamCompanion.Overlay;

/// <summary>
/// Extension methods that register REST endpoints used by the operator dashboard,
/// including the <c>GET /api/diagnostics</c> endpoint for programmatic health access.
/// </summary>
public static class DashboardEndpointExtensions
{
    private static readonly JsonSerializerOptions ResponseOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    /// <summary>
    /// Maps all dashboard and diagnostics REST endpoints.
    /// <list type="bullet">
    ///   <item><c>GET /api/diagnostics</c> — full diagnostic state snapshot</item>
    ///   <item><c>GET /api/dashboard/stats</c> — current session stats summary</item>
    ///   <item><c>GET /api/dashboard/events</c> — recent event timeline</item>
    /// </list>
    /// Call this after <see cref="OverlayEndpointExtensions.MapOverlayEndpoints"/>.
    /// </summary>
    public static WebApplication MapDashboardEndpoints(this WebApplication app)
    {
        app.MapGet("/api/diagnostics", (HttpContext context) =>
        {
            var sessionStore = context.RequestServices.GetRequiredService<ISessionStore>();
            var overlayHost = context.RequestServices.GetRequiredService<IOverlayHost>();
            var schemaMonitor = context.RequestServices.GetRequiredService<ISchemaMonitorService>();
            var obsAccessor = context.RequestServices.GetRequiredService<ObsBridgeAccessor>();
            var obsOptions = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<ObsOptions>>();

            // A.4: read the session's lists only through snapshots (copies built under the
            // store lock), never by enumerating the live lists from this request thread.
            var session = sessionStore.CurrentSession;
            var errorLog = sessionStore.GetErrorLogSnapshot(int.MaxValue);
            var timeline = sessionStore.GetTimelineSnapshot(int.MaxValue);

            var response = BuildDiagnosticsResponse(
                session, errorLog, timeline, overlayHost, schemaMonitor, obsAccessor, obsOptions.CurrentValue);
            return Results.Json(response, ResponseOptions);
        });

        app.MapGet("/api/dashboard/stats", (HttpContext context) =>
        {
            var sessionStore = context.RequestServices.GetRequiredService<ISessionStore>();
            var stats = sessionStore.GetCurrentStats();

            if (stats is null)
                return Results.Json(new { active = false }, ResponseOptions);

            return Results.Json(new
            {
                active = true,
                stats
            }, ResponseOptions);
        });

        app.MapGet("/api/dashboard/events", (HttpContext context) =>
        {
            var sessionStore = context.RequestServices.GetRequiredService<ISessionStore>();
            var session = sessionStore.CurrentSession;

            if (session is null)
                return Results.Json(new { active = false, events = Array.Empty<object>() }, ResponseOptions);

            // Return the last 100 timeline events, newest first — via a snapshot (A.4).
            var recentEvents = sessionStore.GetTimelineSnapshot(100)
                .Reverse()
                .Select(e => new
                {
                    type = e.GetType().Name,
                    occurredAt = e.OccurredAt,
                    detail = e
                })
                .ToArray();

            return Results.Json(new
            {
                active = true,
                events = recentEvents
            }, ResponseOptions);
        });

        return app;
    }

    // ── Diagnostics Response Builder ────────────────────────────────

    private static DiagnosticsResponse BuildDiagnosticsResponse(
        SessionState? session,
        IReadOnlyList<ApiHealthEntry> errorLog,
        IReadOnlyList<Core.Models.Events.StreamEvent> timeline,
        IOverlayHost overlayHost,
        ISchemaMonitorService schemaMonitor,
        ObsBridgeAccessor obsAccessor,
        ObsOptions obsOptions)
    {
        // Cast to concrete types to access implementation-specific properties.
        // These casts are safe because the DI container always registers the concrete types.
        var overlayHostImpl = overlayHost as OverlayHost;
        var schemaMonitorImpl = schemaMonitor as SchemaMonitorService;

        // Recent errors: last 20 from the error-log snapshot, newest first.
        var recentErrors = errorLog
            .TakeLast(20)
            .Reverse()
            .ToArray();

        // Feature health: derive from error log entries with Category == FeatureDegraded.
        var featureNames = new[] { "Followers", "Subscribers", "Gifted Subs", "Chat", "Rants", "Viewer Count", "Stream Status" };
        var featureHealth = featureNames.Select(name =>
        {
            var degraded = errorLog
                .Where(e => e.Category == DiagnosticCategory.FeatureDegraded &&
                            e.AffectedFeatures.Contains(name) &&
                            !e.Resolved)
                .Any();

            var lastSuccess = timeline
                .Where(e => IsFeatureEvent(e, name))
                .Select(e => (DateTimeOffset?)e.OccurredAt)
                .LastOrDefault();

            return new FeatureHealthItem
            {
                Feature = name,
                Status = degraded ? "Degraded" : "Healthy",
                LastSuccessAt = lastSuccess,
                Reason = degraded ? "Schema drift or parse failure detected" : null
            };
        }).ToArray();

        // Schema drift summary.
        var schemaDrift = new SchemaDriftSummary
        {
            BaselineDate = schemaMonitorImpl?.BaselineDate,
            LastCheckAt = errorLog
                .Where(e => e.Category == DiagnosticCategory.SchemaDrift)
                .Select(e => (DateTimeOffset?)e.Timestamp)
                .LastOrDefault(),
            AddedCount = CountDriftEntries(errorLog, "added"),
            RemovedCount = CountDriftEntries(errorLog, "removed"),
            TypeChangedCount = CountDriftEntries(errorLog, "type-changed"),
            AffectedFeatures = errorLog
                .Where(e => e.Category == DiagnosticCategory.SchemaDrift)
                .SelectMany(e => e.AffectedFeatures)
                .Distinct()
                .ToArray()
        };

        // Connection status — now uses ObsBridgeAccessor for real OBS state.
        string obsStatus;
        if (!obsOptions.Enabled)
            obsStatus = "NotConfigured";
        else if (obsAccessor.IsConnected)
            obsStatus = "Connected";
        else
            obsStatus = "Disconnected";

        var connections = new ConnectionStatus
        {
            ObsWebSocket = new ObsConnectionInfo
            {
                Status = obsStatus,
                LastPingAt = obsAccessor.LastPingTime
            },
            OverlayHost = new OverlayHostConnectionInfo
            {
                Listening = true,
                ActiveClients = overlayHostImpl?.ActiveClientCount ?? 0
            }
        };

        // Session uptime as ISO 8601 duration.
        string? sessionUptime = null;
        if (session?.StartedAt is not null)
        {
            var elapsed = (session.EndedAt ?? DateTimeOffset.UtcNow) - session.StartedAt.Value;
            sessionUptime = elapsed.ToString();
        }

        return new DiagnosticsResponse
        {
            FeatureHealth = featureHealth,
            SchemaDrift = schemaDrift,
            Connections = connections,
            RecentErrors = recentErrors,
            SessionUptime = sessionUptime
        };
    }

    private static bool IsFeatureEvent(Core.Models.Events.StreamEvent e, string feature) => feature switch
    {
        "Followers" => e is Core.Models.Events.FollowerAdded,
        "Subscribers" => e is Core.Models.Events.SubscriberAdded,
        "Gifted Subs" => e is Core.Models.Events.GiftedSubReceived,
        "Chat" => e is Core.Models.Events.ChatMessageReceived,
        "Rants" => e is Core.Models.Events.RantReceived,
        "Viewer Count" => e is Core.Models.Events.ViewerCountChanged,
        "Stream Status" => e is Core.Models.Events.StreamStarted or Core.Models.Events.StreamEnded,
        _ => false
    };

    private static int CountDriftEntries(IReadOnlyList<ApiHealthEntry> errorLog, string keyword)
    {
        // Parse the drift message format: "+N added, -N removed, ~N type-changed"
        return errorLog
            .Where(e => e.Category == DiagnosticCategory.SchemaDrift)
            .Sum(e => ExtractDriftCount(e.Message, keyword));
    }

    private static int ExtractDriftCount(string message, string keyword)
    {
        // Expected format: "Schema drift: +3 added, -1 removed, ~2 type-changed. Affected: [...]"
        var searchToken = keyword switch
        {
            "added" => " added",
            "removed" => " removed",
            "type-changed" => " type-changed",
            _ => keyword
        };

        var idx = message.IndexOf(searchToken, StringComparison.Ordinal);
        if (idx < 1)
            return 0;

        // Walk backwards from the space before the keyword to find the number.
        var numEnd = idx;
        var numStart = numEnd - 1;
        while (numStart >= 0 && (char.IsDigit(message[numStart]) || message[numStart] == '+' || message[numStart] == '-' || message[numStart] == '~'))
        {
            numStart--;
        }
        numStart++; // Move past the non-digit character.

        var numStr = message[numStart..numEnd]
            .TrimStart('+', '-', '~');

        return int.TryParse(numStr, out var count) ? count : 0;
    }
}

// ── Response DTOs ─────────────────────────────────────────────────

/// <summary>
/// Complete diagnostics snapshot returned by <c>GET /api/diagnostics</c>.
/// </summary>
public sealed class DiagnosticsResponse
{
    public FeatureHealthItem[] FeatureHealth { get; init; } = [];
    public SchemaDriftSummary SchemaDrift { get; init; } = new();
    public ConnectionStatus Connections { get; init; } = new();
    public ApiHealthEntry[] RecentErrors { get; init; } = [];
    public string? SessionUptime { get; init; }
}

public sealed class FeatureHealthItem
{
    public string Feature { get; init; } = string.Empty;
    public string Status { get; init; } = "Healthy";
    public DateTimeOffset? LastSuccessAt { get; init; }
    public string? Reason { get; init; }
}

public sealed class SchemaDriftSummary
{
    public DateTimeOffset? BaselineDate { get; init; }
    public DateTimeOffset? LastCheckAt { get; init; }
    public int AddedCount { get; init; }
    public int RemovedCount { get; init; }
    public int TypeChangedCount { get; init; }
    public string[] AffectedFeatures { get; init; } = [];
}

public sealed class ConnectionStatus
{
    public ObsConnectionInfo ObsWebSocket { get; init; } = new();
    public OverlayHostConnectionInfo OverlayHost { get; init; } = new();
}

public sealed class ObsConnectionInfo
{
    public string Status { get; init; } = "NotConfigured";
    public DateTimeOffset? LastPingAt { get; init; }
}

public sealed class OverlayHostConnectionInfo
{
    public bool Listening { get; init; }
    public int ActiveClients { get; init; }
}
