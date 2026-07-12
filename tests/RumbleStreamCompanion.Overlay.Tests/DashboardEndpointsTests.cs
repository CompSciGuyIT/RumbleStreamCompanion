using System.Text.Json;
using FluentAssertions;
using RumbleStreamCompanion.Core.Models.Diagnostics;
using RumbleStreamCompanion.Core.Models.Events;
using RumbleStreamCompanion.Core.Models.Session;
using RumbleStreamCompanion.Overlay;

namespace RumbleStreamCompanion.Overlay.Tests;

public class DashboardEndpointsTests
{
    [Fact]
    public void DiagnosticsResponse_SerializesToCamelCase()
    {
        var response = new DiagnosticsResponse
        {
            FeatureHealth =
            [
                new FeatureHealthItem
                {
                    Feature = "Followers",
                    Status = "Healthy",
                    LastSuccessAt = DateTimeOffset.UtcNow,
                    Reason = null
                }
            ],
            SchemaDrift = new SchemaDriftSummary
            {
                BaselineDate = DateTimeOffset.UtcNow,
                LastCheckAt = null,
                AddedCount = 0,
                RemovedCount = 0,
                TypeChangedCount = 0,
                AffectedFeatures = []
            },
            Connections = new ConnectionStatus
            {
                ObsWebSocket = new ObsConnectionInfo
                {
                    Status = "NotConfigured",
                    LastPingAt = null
                },
                OverlayHost = new OverlayHostConnectionInfo
                {
                    Listening = true,
                    ActiveClients = 3
                }
            },
            RecentErrors = [],
            SessionUptime = "01:30:00"
        };

        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
        };

        var json = JsonSerializer.Serialize(response, options);
        using var doc = JsonDocument.Parse(json);

        // Top-level keys should be camelCase.
        doc.RootElement.TryGetProperty("featureHealth", out _).Should().BeTrue();
        doc.RootElement.TryGetProperty("schemaDrift", out _).Should().BeTrue();
        doc.RootElement.TryGetProperty("connections", out _).Should().BeTrue();
        doc.RootElement.TryGetProperty("recentErrors", out _).Should().BeTrue();
        doc.RootElement.TryGetProperty("sessionUptime", out _).Should().BeTrue();

        // Nested properties.
        var connections = doc.RootElement.GetProperty("connections");
        connections.TryGetProperty("obsWebSocket", out _).Should().BeTrue();
        connections.TryGetProperty("overlayHost", out _).Should().BeTrue();

        var overlayHost = connections.GetProperty("overlayHost");
        overlayHost.GetProperty("listening").GetBoolean().Should().BeTrue();
        overlayHost.GetProperty("activeClients").GetInt32().Should().Be(3);
    }

    [Fact]
    public void DiagnosticsResponse_NullFieldsOmitted()
    {
        var response = new DiagnosticsResponse
        {
            FeatureHealth =
            [
                new FeatureHealthItem
                {
                    Feature = "Chat",
                    Status = "Healthy",
                    LastSuccessAt = null,
                    Reason = null
                }
            ],
            SessionUptime = null
        };

        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
        };

        var json = JsonSerializer.Serialize(response, options);
        using var doc = JsonDocument.Parse(json);

        // sessionUptime should be omitted entirely.
        doc.RootElement.TryGetProperty("sessionUptime", out _).Should().BeFalse();

        // Null fields in feature health should be omitted.
        var feature = doc.RootElement.GetProperty("featureHealth")[0];
        feature.TryGetProperty("reason", out _).Should().BeFalse();
        feature.TryGetProperty("lastSuccessAt", out _).Should().BeFalse();
    }

    [Fact]
    public void FeatureHealthItem_DefaultsToHealthy()
    {
        var item = new FeatureHealthItem
        {
            Feature = "Rants"
        };

        item.Status.Should().Be("Healthy");
        item.Reason.Should().BeNull();
        item.LastSuccessAt.Should().BeNull();
    }

    [Fact]
    public void SchemaDriftSummary_DefaultsToZeroCounts()
    {
        var summary = new SchemaDriftSummary();

        summary.AddedCount.Should().Be(0);
        summary.RemovedCount.Should().Be(0);
        summary.TypeChangedCount.Should().Be(0);
        summary.AffectedFeatures.Should().BeEmpty();
        summary.BaselineDate.Should().BeNull();
        summary.LastCheckAt.Should().BeNull();
    }

    [Fact]
    public void ConnectionStatus_DefaultsToNotConfigured()
    {
        var status = new ConnectionStatus();

        status.ObsWebSocket.Status.Should().Be("NotConfigured");
        status.ObsWebSocket.LastPingAt.Should().BeNull();
        status.OverlayHost.Listening.Should().BeFalse();
        status.OverlayHost.ActiveClients.Should().Be(0);
    }

    [Fact]
    public void DiagnosticsResponse_WithRecentErrors_SerializesCorrectly()
    {
        var now = DateTimeOffset.UtcNow;
        var response = new DiagnosticsResponse
        {
            RecentErrors =
            [
                new ApiHealthEntry
                {
                    Timestamp = now,
                    Severity = DiagnosticSeverity.Error,
                    Category = DiagnosticCategory.Network,
                    Message = "Connection timeout after 5000ms",
                    HttpStatusCode = null,
                    AffectedFeatures = ["Chat", "Rants"],
                    Resolved = false
                },
                new ApiHealthEntry
                {
                    Timestamp = now.AddSeconds(-30),
                    Severity = DiagnosticSeverity.Warning,
                    Category = DiagnosticCategory.SchemaDrift,
                    Message = "Schema drift: +1 added, -0 removed, ~0 type-changed. Affected: []",
                    AffectedFeatures = [],
                    Resolved = true
                }
            ],
            SessionUptime = "00:45:12"
        };

        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
        };

        var json = JsonSerializer.Serialize(response, options);
        using var doc = JsonDocument.Parse(json);

        var errors = doc.RootElement.GetProperty("recentErrors");
        errors.GetArrayLength().Should().Be(2);

        var first = errors[0];
        first.GetProperty("severity").GetString().Should().Be("error");
        first.GetProperty("category").GetString().Should().Be("network");
        first.GetProperty("message").GetString().Should().Contain("timeout");
        first.GetProperty("affectedFeatures").GetArrayLength().Should().Be(2);
        first.GetProperty("resolved").GetBoolean().Should().BeFalse();

        var second = errors[1];
        second.GetProperty("severity").GetString().Should().Be("warning");
        second.GetProperty("resolved").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public void DiagnosticsResponse_FullyPopulated_RoundTripsCorrectly()
    {
        var now = DateTimeOffset.UtcNow;

        var original = new DiagnosticsResponse
        {
            FeatureHealth =
            [
                new FeatureHealthItem { Feature = "Followers", Status = "Healthy", LastSuccessAt = now },
                new FeatureHealthItem { Feature = "Chat", Status = "Degraded", Reason = "Schema drift" }
            ],
            SchemaDrift = new SchemaDriftSummary
            {
                BaselineDate = now.AddHours(-2),
                LastCheckAt = now,
                AddedCount = 2,
                RemovedCount = 1,
                TypeChangedCount = 0,
                AffectedFeatures = ["Chat"]
            },
            Connections = new ConnectionStatus
            {
                ObsWebSocket = new ObsConnectionInfo { Status = "Connected", LastPingAt = now },
                OverlayHost = new OverlayHostConnectionInfo { Listening = true, ActiveClients = 5 }
            },
            RecentErrors =
            [
                new ApiHealthEntry
                {
                    Timestamp = now,
                    Severity = DiagnosticSeverity.Critical,
                    Category = DiagnosticCategory.HttpStatus,
                    Message = "HTTP 503",
                    HttpStatusCode = 503,
                    AffectedFeatures = [],
                    Resolved = false
                }
            ],
            SessionUptime = "02:15:30"
        };

        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
        };

        var json = JsonSerializer.Serialize(original, options);
        var deserialized = JsonSerializer.Deserialize<DiagnosticsResponse>(json, options);

        deserialized.Should().NotBeNull();
        deserialized!.FeatureHealth.Should().HaveCount(2);
        deserialized.SchemaDrift.AddedCount.Should().Be(2);
        deserialized.SchemaDrift.RemovedCount.Should().Be(1);
        deserialized.Connections.OverlayHost.ActiveClients.Should().Be(5);
        deserialized.RecentErrors.Should().HaveCount(1);
        deserialized.RecentErrors[0].HttpStatusCode.Should().Be(503);
        deserialized.SessionUptime.Should().Be("02:15:30");
    }
}
