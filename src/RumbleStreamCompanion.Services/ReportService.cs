using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Core.Interfaces;
using RumbleStreamCompanion.Core.Models.Diagnostics;
using RumbleStreamCompanion.Core.Models.Events;
using RumbleStreamCompanion.Core.Models.Session;

namespace RumbleStreamCompanion.Services;

/// <summary>
/// Generates stream session reports in JSON and/or Markdown format.
/// Reports can be generated on-demand (mid-stream) or automatically at stream end.
/// </summary>
public sealed class ReportService : IReportService
{
    private readonly ILogger<ReportService> _logger;
    private readonly ReportOptions _options;

    private static readonly JsonSerializerOptions JsonWriteOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    public ReportService(
        IOptions<ReportOptions> options,
        ILogger<ReportService> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<string> GenerateReportAsync(SessionState session, CancellationToken cancellationToken)
    {
        var report = BuildReportData(session);
        var dir = EnsureOutputDirectory();
        var timestamp = (session.EndedAt ?? DateTimeOffset.UtcNow).ToString("yyyyMMdd-HHmmss");
        var baseName = $"stream-report-{timestamp}";

        string primaryPath;

        var format = _options.Format.ToLowerInvariant();
        if (format.Contains("json") && format.Contains("markdown"))
        {
            var jsonPath = Path.Combine(dir, $"{baseName}.json");
            var mdPath = Path.Combine(dir, $"{baseName}.md");
            await WriteJsonAsync(jsonPath, report, cancellationToken);
            await WriteMarkdownAsync(mdPath, report, session, cancellationToken);
            primaryPath = mdPath;
            _logger.LogInformation("Report saved: {JsonPath} and {MdPath}", jsonPath, mdPath);
        }
        else if (format.Contains("json"))
        {
            primaryPath = Path.Combine(dir, $"{baseName}.json");
            await WriteJsonAsync(primaryPath, report, cancellationToken);
            _logger.LogInformation("Report saved: {Path}", primaryPath);
        }
        else
        {
            primaryPath = Path.Combine(dir, $"{baseName}.md");
            await WriteMarkdownAsync(primaryPath, report, session, cancellationToken);
            _logger.LogInformation("Report saved: {Path}", primaryPath);
        }

        return primaryPath;
    }

    /// <inheritdoc />
    public async Task FlushPartialReportAsync(SessionState session, CancellationToken cancellationToken)
    {
        var report = BuildReportData(session);
        var dir = EnsureOutputDirectory();
        var path = Path.Combine(dir, "partial-report-latest.json");

        await WriteJsonAsync(path, report, cancellationToken);
        _logger.LogDebug("Partial report flushed to {Path}", path);
    }

    // ── Report Data Model ───────────────────────────────────────────

    /// <summary>
    /// Builds the structured report data from the session state.
    /// This is the shape that gets serialized to JSON and drives Markdown generation.
    /// </summary>
    public static ReportData BuildReportData(SessionState session)
    {
        // A.4: this runs from the shutdown hook (a non-poll thread) while the poll loop may
        // still be mutating the session's lists. Take defensive copies up front so the rest
        // of report building enumerates stable collections rather than the live lists.
        var events = session.EventTimeline.ToArray();
        var chatMessages = session.ChatMessages.ToArray();
        var errors = session.ErrorLog.ToArray();
        var samples = session.ViewerSamples.ToArray();

        var duration = session.EndedAt.HasValue && session.StartedAt.HasValue
            ? session.EndedAt.Value - session.StartedAt.Value
            : session.StartedAt.HasValue
                ? DateTimeOffset.UtcNow - session.StartedAt.Value
                : TimeSpan.Zero;

        var avgViewers = samples.Length > 0
            ? Math.Round(samples.Average(s => s.Value), 1)
            : 0.0;

        // Top supporters analysis.
        var rants = events.OfType<RantReceived>().ToList();
        var highestRant = rants.OrderByDescending(r => r.AmountCents).FirstOrDefault();

        var rantsByUser = rants
            .GroupBy(r => r.Username)
            .Select(g => new { Username = g.Key, TotalCents = g.Sum(r => r.AmountCents) })
            .OrderByDescending(x => x.TotalCents)
            .FirstOrDefault();

        var firstFollower = events.OfType<FollowerAdded>().FirstOrDefault();

        // Chat engagement.
        var uniqueChatters = chatMessages
            .Select(m => m.Username)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();

        var chatRate = duration.TotalMinutes > 0
            ? Math.Round(chatMessages.Length / duration.TotalMinutes, 1)
            : 0.0;

        // Diagnostics.
        var errorBreakdown = errors
            .GroupBy(e => e.Category)
            .ToDictionary(g => g.Key.ToString(), g => g.Count());

        var notableIncidents = errors
            .Where(e => e.Severity is DiagnosticSeverity.Critical or DiagnosticSeverity.Error)
            .Select(e => new IncidentEntry
            {
                Timestamp = e.Timestamp,
                Severity = e.Severity.ToString(),
                Category = e.Category.ToString(),
                Message = e.Message
            })
            .ToList();

        var driftEvents = events
            .OfType<ApiSchemaDriftDetected>()
            .Select(d => new DriftEntry
            {
                DetectedAt = d.OccurredAt,
                AddedCount = d.AddedFields.Count,
                RemovedCount = d.RemovedFields.Count,
                TypeChangedCount = d.ChangedTypeFields.Count,
                AffectedFeatures = d.AffectedFeatures.ToList()
            })
            .ToList();

        // Timeline — notable events only (no raw chat).
        var timeline = events
            .Where(e => e is not ChatMessageReceived)
            .Select(e => new TimelineEntry
            {
                Timestamp = e.OccurredAt,
                EventType = e.GetType().Name,
                Summary = SummarizeEvent(e)
            })
            .ToList();

        return new ReportData
        {
            SessionId = session.SessionId,
            StreamSummary = new StreamSummarySection
            {
                StreamId = session.StreamId,
                Title = session.Title,
                Category = session.Category,
                StartedAt = session.StartedAt,
                EndedAt = session.EndedAt,
                Duration = FormatDuration(duration),
                DurationSeconds = (int)duration.TotalSeconds,
                IsComplete = session.EndedAt.HasValue
            },
            Audience = new AudienceSection
            {
                PeakViewers = session.PeakViewers,
                AverageViewers = avgViewers,
                ViewerSampleCount = samples.Length
            },
            Support = new SupportSection
            {
                FollowersGained = session.FollowersGained,
                SubscribersGained = session.SubscribersGained,
                GiftedSubsCount = session.GiftedSubsCount,
                TotalRantDollars = session.TotalRantDollars,
                RantCount = session.RantCount
            },
            TopSupporters = new TopSupportersSection
            {
                HighestRantUsername = highestRant?.Username,
                HighestRantDollars = highestRant is not null ? (decimal)highestRant.AmountCents / 100 : null,
                MostTippedUsername = rantsByUser?.Username,
                MostTippedTotalDollars = rantsByUser is not null ? (decimal)rantsByUser.TotalCents / 100 : null,
                FirstFollower = firstFollower?.Username
            },
            Engagement = new EngagementSection
            {
                TotalChatMessages = chatMessages.Length,
                UniqueChatters = uniqueChatters,
                ChatRatePerMinute = chatRate,
                HypeCount = session.HypeCount
            },
            Diagnostics = new DiagnosticsSection
            {
                ErrorLogCount = errors.Length,
                ErrorBreakdown = errorBreakdown,
                NotableIncidents = notableIncidents,
                DriftEvents = driftEvents
            },
            Timeline = timeline
        };
    }

    // ── Markdown Generation ─────────────────────────────────────────

    private static async Task WriteMarkdownAsync(
        string path, ReportData report, SessionState session, CancellationToken ct)
    {
        var sb = new StringBuilder();
        var s = report.StreamSummary;

        sb.AppendLine($"# Stream Report — {s.Title ?? "Untitled"}");
        sb.AppendLine();

        // Stream Summary.
        sb.AppendLine("## Stream Summary");
        sb.AppendLine();
        sb.AppendLine($"| Field | Value |");
        sb.AppendLine($"|---|---|");
        sb.AppendLine($"| Stream ID | {s.StreamId ?? "N/A"} |");
        sb.AppendLine($"| Title | {s.Title ?? "N/A"} |");
        sb.AppendLine($"| Category | {s.Category ?? "N/A"} |");
        sb.AppendLine($"| Started | {s.StartedAt?.ToString("yyyy-MM-dd HH:mm:ss zzz") ?? "N/A"} |");
        sb.AppendLine($"| Ended | {(s.EndedAt.HasValue ? s.EndedAt.Value.ToString("yyyy-MM-dd HH:mm:ss zzz") : "In progress")} |");
        sb.AppendLine($"| Duration | {s.Duration} |");
        sb.AppendLine($"| Status | {(s.IsComplete ? "Complete" : "In Progress")} |");
        sb.AppendLine();

        // Audience.
        var a = report.Audience;
        sb.AppendLine("## Audience");
        sb.AppendLine();
        sb.AppendLine($"| Metric | Value |");
        sb.AppendLine($"|---|---|");
        sb.AppendLine($"| Peak Viewers | {a.PeakViewers} |");
        sb.AppendLine($"| Average Viewers | {a.AverageViewers:F1} |");
        sb.AppendLine($"| Viewer Samples | {a.ViewerSampleCount} |");
        sb.AppendLine();

        // Support.
        var sup = report.Support;
        sb.AppendLine("## Support");
        sb.AppendLine();
        sb.AppendLine($"| Metric | Value |");
        sb.AppendLine($"|---|---|");
        sb.AppendLine($"| Followers Gained | {sup.FollowersGained} |");
        sb.AppendLine($"| Subscribers Gained | {sup.SubscribersGained} |");
        sb.AppendLine($"| Gifted Subs | {sup.GiftedSubsCount} |");
        sb.AppendLine($"| Rant Revenue | ${sup.TotalRantDollars:F2} |");
        sb.AppendLine($"| Rant Count | {sup.RantCount} |");
        sb.AppendLine();

        // Top Supporters.
        var top = report.TopSupporters;
        sb.AppendLine("## Top Supporters");
        sb.AppendLine();
        sb.AppendLine($"| Recognition | User | Amount |");
        sb.AppendLine($"|---|---|---|");
        sb.AppendLine($"| Highest Single Rant | {top.HighestRantUsername ?? "None"} | {(top.HighestRantDollars.HasValue ? $"${top.HighestRantDollars.Value:F2}" : "N/A")} |");
        sb.AppendLine($"| Most Tipped Overall | {top.MostTippedUsername ?? "None"} | {(top.MostTippedTotalDollars.HasValue ? $"${top.MostTippedTotalDollars.Value:F2}" : "N/A")} |");
        sb.AppendLine($"| First Follower | {top.FirstFollower ?? "None"} | — |");
        sb.AppendLine();

        // Engagement.
        var eng = report.Engagement;
        sb.AppendLine("## Engagement");
        sb.AppendLine();
        sb.AppendLine($"| Metric | Value |");
        sb.AppendLine($"|---|---|");
        sb.AppendLine($"| Total Chat Messages | {eng.TotalChatMessages} |");
        sb.AppendLine($"| Unique Chatters | {eng.UniqueChatters} |");
        sb.AppendLine($"| Chat Rate | {eng.ChatRatePerMinute:F1} msgs/min |");
        sb.AppendLine();

        // API Health & Diagnostics.
        var diag = report.Diagnostics;
        sb.AppendLine("## API Health & Diagnostics");
        sb.AppendLine();

        if (diag.ErrorBreakdown.Count > 0)
        {
            sb.AppendLine("**Error Breakdown**");
            sb.AppendLine();
            sb.AppendLine($"| Category | Count |");
            sb.AppendLine($"|---|---|");
            foreach (var (category, count) in diag.ErrorBreakdown.OrderByDescending(kv => kv.Value))
            {
                sb.AppendLine($"| {category} | {count} |");
            }
            sb.AppendLine();
        }
        else
        {
            sb.AppendLine("No API errors recorded during this session.");
            sb.AppendLine();
        }

        if (diag.DriftEvents.Count > 0)
        {
            sb.AppendLine("**Schema Drift Log**");
            sb.AppendLine();
            sb.AppendLine($"| Detected At | Added | Removed | Type Changed | Affected Features |");
            sb.AppendLine($"|---|---|---|---|---|");
            foreach (var d in diag.DriftEvents)
            {
                sb.AppendLine($"| {d.DetectedAt:yyyy-MM-dd HH:mm:ss} | {d.AddedCount} | {d.RemovedCount} | {d.TypeChangedCount} | {string.Join(", ", d.AffectedFeatures)} |");
            }
            sb.AppendLine();
        }

        if (diag.NotableIncidents.Count > 0)
        {
            sb.AppendLine("**Notable Incidents**");
            sb.AppendLine();
            sb.AppendLine($"| Timestamp | Severity | Category | Message |");
            sb.AppendLine($"|---|---|---|---|");
            foreach (var inc in diag.NotableIncidents)
            {
                sb.AppendLine($"| {inc.Timestamp:yyyy-MM-dd HH:mm:ss} | {inc.Severity} | {inc.Category} | {inc.Message} |");
            }
            sb.AppendLine();
        }

        // Timeline.
        if (report.Timeline.Count > 0)
        {
            sb.AppendLine("## Timeline");
            sb.AppendLine();
            sb.AppendLine($"| Time | Event | Details |");
            sb.AppendLine($"|---|---|---|");
            foreach (var entry in report.Timeline)
            {
                sb.AppendLine($"| {entry.Timestamp:HH:mm:ss} | {entry.EventType} | {entry.Summary} |");
            }
            sb.AppendLine();
        }

        sb.AppendLine("---");
        sb.AppendLine($"*Report generated at {DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm:ss} UTC*");

        await File.WriteAllTextAsync(path, sb.ToString(), ct);
    }

    // ── JSON Generation ─────────────────────────────────────────────

    private static async Task WriteJsonAsync(string path, ReportData report, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(report, JsonWriteOptions);
        await File.WriteAllTextAsync(path, json, ct);
    }

    // ── Helpers ──────────────────────────────────────────────────────

    private string EnsureOutputDirectory()
    {
        var dir = _options.OutputDirectory;
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string FormatDuration(TimeSpan duration)
    {
        if (duration.TotalHours >= 1)
            return $"{(int)duration.TotalHours}h {duration.Minutes}m {duration.Seconds}s";
        if (duration.TotalMinutes >= 1)
            return $"{(int)duration.TotalMinutes}m {duration.Seconds}s";
        return $"{(int)duration.TotalSeconds}s";
    }

    private static string SummarizeEvent(StreamEvent e)
    {
        return e switch
        {
            StreamStarted s => $"Stream started: {s.Title}",
            StreamEnded s => $"Stream ended after {s.Duration:hh\\:mm\\:ss}",
            FollowerAdded f => $"New follower: {f.Username}",
            SubscriberAdded s => $"New subscriber: {s.Username} (${s.AmountDollars:F2})",
            GiftedSubReceived g => $"Gifted sub from {g.PurchasedBy} ({g.TotalGifts} gifts)",
            RantReceived r => $"Rant from {r.Username}: ${r.AmountDollars:F2}",
            MilestoneReached m => $"Milestone: {m.Threshold} {m.MilestoneType}",
            ViewerCountChanged v => $"Viewers: {v.Previous} → {v.Current}",
            ApiSchemaDriftDetected d => $"Schema drift: +{d.AddedFields.Count} -{d.RemovedFields.Count} ~{d.ChangedTypeFields.Count}",
            ApiHealthChanged h => $"{h.Feature}: {(h.IsHealthy ? "Healthy" : "Degraded")} — {h.Reason}",
            _ => e.GetType().Name
        };
    }
}

// ── Report Data Transfer Objects ────────────────────────────────────

// These are in the same file for simplicity — they are internal DTOs
// used only by ReportService for serialization.

public sealed class ReportData
{
    public string SessionId { get; init; } = string.Empty;
    public StreamSummarySection StreamSummary { get; init; } = new();
    public AudienceSection Audience { get; init; } = new();
    public SupportSection Support { get; init; } = new();
    public TopSupportersSection TopSupporters { get; init; } = new();
    public EngagementSection Engagement { get; init; } = new();
    public DiagnosticsSection Diagnostics { get; init; } = new();
    public List<TimelineEntry> Timeline { get; init; } = [];
}

public sealed class StreamSummarySection
{
    public string? StreamId { get; init; }
    public string? Title { get; init; }
    public string? Category { get; init; }
    public DateTimeOffset? StartedAt { get; init; }
    public DateTimeOffset? EndedAt { get; init; }
    public string Duration { get; init; } = string.Empty;
    public int DurationSeconds { get; init; }
    public bool IsComplete { get; init; }
}

public sealed class AudienceSection
{
    public int PeakViewers { get; init; }
    public double AverageViewers { get; init; }
    public int ViewerSampleCount { get; init; }
}

public sealed class SupportSection
{
    public int FollowersGained { get; init; }
    public int SubscribersGained { get; init; }
    public int GiftedSubsCount { get; init; }
    public decimal TotalRantDollars { get; init; }
    public int RantCount { get; init; }
}

public sealed class TopSupportersSection
{
    public string? HighestRantUsername { get; init; }
    public decimal? HighestRantDollars { get; init; }
    public string? MostTippedUsername { get; init; }
    public decimal? MostTippedTotalDollars { get; init; }
    public string? FirstFollower { get; init; }
}

public sealed class EngagementSection
{
    public int TotalChatMessages { get; init; }
    public int UniqueChatters { get; init; }
    public double ChatRatePerMinute { get; init; }
    public int HypeCount { get; init; }
}

public sealed class DiagnosticsSection
{
    public int ErrorLogCount { get; init; }
    public Dictionary<string, int> ErrorBreakdown { get; init; } = [];
    public List<IncidentEntry> NotableIncidents { get; init; } = [];
    public List<DriftEntry> DriftEvents { get; init; } = [];
}

public sealed class TimelineEntry
{
    public DateTimeOffset Timestamp { get; init; }
    public string EventType { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
}

public sealed class IncidentEntry
{
    public DateTimeOffset Timestamp { get; init; }
    public string Severity { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
}

public sealed class DriftEntry
{
    public DateTimeOffset DetectedAt { get; init; }
    public int AddedCount { get; init; }
    public int RemovedCount { get; init; }
    public int TypeChangedCount { get; init; }
    public List<string> AffectedFeatures { get; init; } = [];
}
