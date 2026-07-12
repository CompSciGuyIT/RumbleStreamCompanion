using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RumbleStreamCompanion.Core.Configuration;
using RumbleStreamCompanion.Core.Models.Diagnostics;
using RumbleStreamCompanion.Core.Models.Events;
using RumbleStreamCompanion.Core.Models.Session;
using RumbleStreamCompanion.Services;

namespace RumbleStreamCompanion.Services.Tests;

public class ReportServiceTests : IDisposable
{
    private readonly string _outputDir;
    private readonly ReportService _sut;

    private static readonly DateTimeOffset StartTime = new(2026, 4, 19, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset EndTime = new(2026, 4, 19, 14, 30, 0, TimeSpan.Zero);

    public ReportServiceTests()
    {
        _outputDir = Path.Combine(Path.GetTempPath(), $"report-tests-{Guid.NewGuid():N}");
        var options = Options.Create(new ReportOptions
        {
            OutputDirectory = _outputDir,
            Format = "json+markdown"
        });
        _sut = new ReportService(options, NullLogger<ReportService>.Instance);
    }

    public void Dispose()
    {
        if (Directory.Exists(_outputDir))
        {
            Directory.Delete(_outputDir, true);
        }
    }

    // ── Helpers ──────────────────────────────────────────────────────

    private static SessionState MakePopulatedSession()
    {
        var session = new SessionState
        {
            SessionId = "sess-001",
            StreamId = "ls-1",
            Title = "Test Stream",
            Category = "Gaming",
            StartedAt = StartTime,
            EndedAt = EndTime,
            FollowersGained = 15,
            SubscribersGained = 3,
            GiftedSubsCount = 2,
            TotalRantDollars = 75.50m,
            RantCount = 5,
            PeakViewers = 250,
            ViewerSamples =
            [
                new ViewerSample { Value = 100, SampledAt = StartTime.AddMinutes(10) },
                new ViewerSample { Value = 200, SampledAt = StartTime.AddMinutes(20) },
                new ViewerSample { Value = 250, SampledAt = StartTime.AddMinutes(30) },
                new ViewerSample { Value = 150, SampledAt = StartTime.AddMinutes(40) }
            ]
        };

        // Add timeline events.
        session.EventTimeline.Add(new StreamStarted
        {
            StreamId = "ls-1",
            Title = "Test Stream",
            Category = "Gaming",
            OccurredAt = StartTime
        });

        session.EventTimeline.Add(new FollowerAdded
        {
            Username = "alice",
            FollowedOn = StartTime.AddMinutes(5)
        });

        session.EventTimeline.Add(new RantReceived
        {
            Username = "bob",
            AmountCents = 2000,
            AmountDollars = 20m,
            Message = "Great stream!",
            OccurredAt = StartTime.AddMinutes(15)
        });

        session.EventTimeline.Add(new RantReceived
        {
            Username = "bob",
            AmountCents = 1500,
            AmountDollars = 15m,
            Message = "Another one!",
            OccurredAt = StartTime.AddMinutes(45)
        });

        session.EventTimeline.Add(new RantReceived
        {
            Username = "charlie",
            AmountCents = 5000,
            AmountDollars = 50m,
            Message = "Mega rant!",
            OccurredAt = StartTime.AddMinutes(60)
        });

        session.EventTimeline.Add(new ViewerCountChanged
        {
            Previous = 100,
            Current = 250,
            OccurredAt = StartTime.AddMinutes(30)
        });

        session.EventTimeline.Add(new MilestoneReached
        {
            MilestoneType = "Followers",
            Threshold = 10,
            OccurredAt = StartTime.AddMinutes(90)
        });

        session.EventTimeline.Add(new StreamEnded
        {
            StreamId = "ls-1",
            Duration = EndTime - StartTime,
            OccurredAt = EndTime
        });

        // Add chat messages.
        session.ChatMessages.Add(new ChatMessageReceived
        {
            Username = "alice",
            Text = "Hello!",
            OccurredAt = StartTime.AddMinutes(2)
        });
        session.ChatMessages.Add(new ChatMessageReceived
        {
            Username = "bob",
            Text = "Hi there!",
            OccurredAt = StartTime.AddMinutes(3)
        });
        session.ChatMessages.Add(new ChatMessageReceived
        {
            Username = "alice",
            Text = "Great stream!",
            OccurredAt = StartTime.AddMinutes(10)
        });

        // Add error log entries.
        session.ErrorLog.Add(new ApiHealthEntry
        {
            Timestamp = StartTime.AddMinutes(20),
            Severity = DiagnosticSeverity.Warning,
            Category = DiagnosticCategory.Network,
            Message = "Request timed out"
        });
        session.ErrorLog.Add(new ApiHealthEntry
        {
            Timestamp = StartTime.AddMinutes(25),
            Severity = DiagnosticSeverity.Error,
            Category = DiagnosticCategory.RateLimit,
            Message = "Rate limited by Rumble API"
        });

        return session;
    }

    private static SessionState MakeMinimalSession()
    {
        return new SessionState
        {
            SessionId = "sess-min",
            StreamId = "ls-2",
            Title = "Quiet Stream",
            StartedAt = StartTime,
            EndedAt = StartTime.AddMinutes(30)
        };
    }

    // ── Report Generation ───────────────────────────────────────────

    [Fact]
    public async Task GenerateReport_BothFormats_CreatesTwoFiles()
    {
        var session = MakePopulatedSession();

        var result = await _sut.GenerateReportAsync(session, CancellationToken.None);

        Assert.EndsWith(".md", result);
        var files = Directory.GetFiles(_outputDir);
        Assert.Equal(2, files.Length);
        Assert.Contains(files, f => f.EndsWith(".json"));
        Assert.Contains(files, f => f.EndsWith(".md"));
    }

    [Fact]
    public async Task GenerateReport_JsonOnly_CreatesOneFile()
    {
        var options = Options.Create(new ReportOptions
        {
            OutputDirectory = _outputDir,
            Format = "json"
        });
        var sut = new ReportService(options, NullLogger<ReportService>.Instance);
        var session = MakePopulatedSession();

        var result = await sut.GenerateReportAsync(session, CancellationToken.None);

        Assert.EndsWith(".json", result);
        var files = Directory.GetFiles(_outputDir);
        Assert.Single(files);
    }

    [Fact]
    public async Task GenerateReport_MarkdownOnly_CreatesOneFile()
    {
        var options = Options.Create(new ReportOptions
        {
            OutputDirectory = _outputDir,
            Format = "markdown"
        });
        var sut = new ReportService(options, NullLogger<ReportService>.Instance);
        var session = MakePopulatedSession();

        var result = await sut.GenerateReportAsync(session, CancellationToken.None);

        Assert.EndsWith(".md", result);
        var files = Directory.GetFiles(_outputDir);
        Assert.Single(files);
    }

    // ── JSON Content ────────────────────────────────────────────────

    [Fact]
    public async Task GenerateReport_JsonContainsAllSections()
    {
        var session = MakePopulatedSession();
        await _sut.GenerateReportAsync(session, CancellationToken.None);

        var jsonFile = Directory.GetFiles(_outputDir, "*.json").Single();
        var json = await File.ReadAllTextAsync(jsonFile);
        var report = JsonSerializer.Deserialize<JsonElement>(json);

        Assert.True(report.TryGetProperty("SessionId", out _));
        Assert.True(report.TryGetProperty("StreamSummary", out _));
        Assert.True(report.TryGetProperty("Audience", out _));
        Assert.True(report.TryGetProperty("Support", out _));
        Assert.True(report.TryGetProperty("TopSupporters", out _));
        Assert.True(report.TryGetProperty("Engagement", out _));
        Assert.True(report.TryGetProperty("Diagnostics", out _));
        Assert.True(report.TryGetProperty("Timeline", out _));
    }

    [Fact]
    public async Task GenerateReport_JsonStreamSummaryAccurate()
    {
        var session = MakePopulatedSession();
        await _sut.GenerateReportAsync(session, CancellationToken.None);

        var jsonFile = Directory.GetFiles(_outputDir, "*.json").Single();
        var json = await File.ReadAllTextAsync(jsonFile);
        var report = JsonSerializer.Deserialize<ReportData>(json);

        Assert.NotNull(report);
        Assert.Equal("sess-001", report!.SessionId);
        Assert.Equal("Test Stream", report.StreamSummary.Title);
        Assert.Equal("Gaming", report.StreamSummary.Category);
        Assert.True(report.StreamSummary.IsComplete);
        Assert.Equal(9000, report.StreamSummary.DurationSeconds); // 2.5 hours
    }

    [Fact]
    public async Task GenerateReport_JsonSupportCountsAccurate()
    {
        var session = MakePopulatedSession();
        await _sut.GenerateReportAsync(session, CancellationToken.None);

        var jsonFile = Directory.GetFiles(_outputDir, "*.json").Single();
        var json = await File.ReadAllTextAsync(jsonFile);
        var report = JsonSerializer.Deserialize<ReportData>(json);

        Assert.NotNull(report);
        Assert.Equal(15, report!.Support.FollowersGained);
        Assert.Equal(3, report.Support.SubscribersGained);
        Assert.Equal(2, report.Support.GiftedSubsCount);
        Assert.Equal(75.50m, report.Support.TotalRantDollars);
        Assert.Equal(5, report.Support.RantCount);
    }

    // ── Markdown Content ────────────────────────────────────────────

    [Fact]
    public async Task GenerateReport_MarkdownContainsHeadings()
    {
        var session = MakePopulatedSession();
        await _sut.GenerateReportAsync(session, CancellationToken.None);

        var mdFile = Directory.GetFiles(_outputDir, "*.md").Single();
        var md = await File.ReadAllTextAsync(mdFile);

        Assert.Contains("# Stream Report", md);
        Assert.Contains("## Stream Summary", md);
        Assert.Contains("## Audience", md);
        Assert.Contains("## Support", md);
        Assert.Contains("## Top Supporters", md);
        Assert.Contains("## Engagement", md);
        Assert.Contains("## API Health & Diagnostics", md);
        Assert.Contains("## Timeline", md);
    }

    [Fact]
    public async Task GenerateReport_MarkdownContainsStreamTitle()
    {
        var session = MakePopulatedSession();
        await _sut.GenerateReportAsync(session, CancellationToken.None);

        var mdFile = Directory.GetFiles(_outputDir, "*.md").Single();
        var md = await File.ReadAllTextAsync(mdFile);

        Assert.Contains("Test Stream", md);
    }

    [Fact]
    public async Task GenerateReport_MarkdownContainsTopSupporters()
    {
        var session = MakePopulatedSession();
        await _sut.GenerateReportAsync(session, CancellationToken.None);

        var mdFile = Directory.GetFiles(_outputDir, "*.md").Single();
        var md = await File.ReadAllTextAsync(mdFile);

        // charlie had the highest single rant ($50), bob had the most total ($35).
        Assert.Contains("charlie", md);
        Assert.Contains("bob", md);
        Assert.Contains("alice", md); // first follower
    }

    [Fact]
    public async Task GenerateReport_MarkdownContainsErrorBreakdown()
    {
        var session = MakePopulatedSession();
        await _sut.GenerateReportAsync(session, CancellationToken.None);

        var mdFile = Directory.GetFiles(_outputDir, "*.md").Single();
        var md = await File.ReadAllTextAsync(mdFile);

        Assert.Contains("Network", md);
        Assert.Contains("RateLimit", md);
    }

    // ── Top Supporters Logic ────────────────────────────────────────

    [Fact]
    public void BuildReportData_HighestRant_IsCorrect()
    {
        var session = MakePopulatedSession();
        var report = ReportService.BuildReportData(session);

        Assert.Equal("charlie", report.TopSupporters.HighestRantUsername);
        Assert.Equal(50.00m, report.TopSupporters.HighestRantDollars);
    }

    [Fact]
    public void BuildReportData_MostTipped_IsCorrect()
    {
        var session = MakePopulatedSession();
        var report = ReportService.BuildReportData(session);

        // charlie: $50 total.
        Assert.Equal("charlie", report.TopSupporters.MostTippedUsername);
        Assert.Equal(50.00m, report.TopSupporters.MostTippedTotalDollars);
    }

    [Fact]
    public void BuildReportData_FirstFollower_IsCorrect()
    {
        var session = MakePopulatedSession();
        var report = ReportService.BuildReportData(session);

        Assert.Equal("alice", report.TopSupporters.FirstFollower);
    }

    // ── Engagement ──────────────────────────────────────────────────

    [Fact]
    public void BuildReportData_Engagement_Accurate()
    {
        var session = MakePopulatedSession();
        var report = ReportService.BuildReportData(session);

        Assert.Equal(3, report.Engagement.TotalChatMessages);
        Assert.Equal(2, report.Engagement.UniqueChatters); // alice and bob
    }

    // ── Average Viewers ─────────────────────────────────────────────

    [Fact]
    public void BuildReportData_AverageViewers_Computed()
    {
        var session = MakePopulatedSession();
        var report = ReportService.BuildReportData(session);

        // (100 + 200 + 250 + 150) / 4 = 175.0
        Assert.Equal(175.0, report.Audience.AverageViewers);
        Assert.Equal(250, report.Audience.PeakViewers);
    }

    // ── Minimal Session ─────────────────────────────────────────────

    [Fact]
    public async Task GenerateReport_MinimalSession_DoesNotThrow()
    {
        var session = MakeMinimalSession();

        var result = await _sut.GenerateReportAsync(session, CancellationToken.None);

        Assert.True(File.Exists(result));
    }

    [Fact]
    public void BuildReportData_MinimalSession_TopSupportersAllNull()
    {
        var session = MakeMinimalSession();
        var report = ReportService.BuildReportData(session);

        Assert.Null(report.TopSupporters.HighestRantUsername);
        Assert.Null(report.TopSupporters.MostTippedUsername);
        Assert.Null(report.TopSupporters.FirstFollower);
    }

    // ── Partial Report ──────────────────────────────────────────────

    [Fact]
    public async Task FlushPartialReport_WritesLatestJson()
    {
        var session = MakePopulatedSession();

        await _sut.FlushPartialReportAsync(session, CancellationToken.None);

        var path = Path.Combine(_outputDir, "partial-report-latest.json");
        Assert.True(File.Exists(path));

        var json = await File.ReadAllTextAsync(path);
        var report = JsonSerializer.Deserialize<JsonElement>(json);
        Assert.True(report.TryGetProperty("SessionId", out var idElement));
        Assert.Equal("sess-001", idElement.GetString());
    }

    // ── Timeline ────────────────────────────────────────────────────

    [Fact]
    public void BuildReportData_Timeline_ExcludesChatMessages()
    {
        var session = MakePopulatedSession();
        var report = ReportService.BuildReportData(session);

        // Timeline should not contain ChatMessageReceived entries.
        Assert.DoesNotContain(report.Timeline, t => t.EventType == "ChatMessageReceived");

        // But should contain other events.
        Assert.Contains(report.Timeline, t => t.EventType == "StreamStarted");
        Assert.Contains(report.Timeline, t => t.EventType == "RantReceived");
        Assert.Contains(report.Timeline, t => t.EventType == "MilestoneReached");
    }

    [Fact]
    public void BuildReportData_Diagnostics_IncludesNotableIncidents()
    {
        var session = MakePopulatedSession();
        var report = ReportService.BuildReportData(session);

        // Only Error and Critical are notable — the session has one Error entry (RateLimit).
        Assert.Single(report.Diagnostics.NotableIncidents);
        Assert.Equal("RateLimit", report.Diagnostics.NotableIncidents[0].Category);
    }
}
