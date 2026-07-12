using System.Text.Json.Serialization;

namespace RumbleStreamCompanion.Core.Models.Events;

/// <summary>
/// Cross-process event envelope (contracts §4 — EcosystemEvent v1).
/// Serialized as JSON and POSTed to Sentinel ingest.
/// </summary>
public sealed record EcosystemEvent
{
    /// <summary>ULID identifier for the event.</summary>
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    /// <summary>ISO 8601 timestamp.</summary>
    [JsonPropertyName("ts")]
    public required string Ts { get; init; }

    /// <summary>Originating service. Always <c>"rsc"</c> for this app.</summary>
    [JsonPropertyName("source")]
    public string Source { get; init; } = "rsc";

    /// <summary>Dotted-lowercase event kind (e.g. <c>rsc.stream.started</c>).</summary>
    [JsonPropertyName("kind")]
    public required string Kind { get; init; }

    /// <summary>Event severity: info, warning, error.</summary>
    [JsonPropertyName("severity")]
    public string Severity { get; init; } = "info";

    /// <summary>Optional deduplication key.</summary>
    [JsonPropertyName("dedupe_key")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DedupeKey { get; init; }

    /// <summary>Event payload (≤4KB when serialized).</summary>
    [JsonPropertyName("payload")]
    public required object Payload { get; init; }

    /// <summary>Optional stream mode (e.g. "live", "offline").</summary>
    [JsonPropertyName("mode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Mode { get; init; }
}
