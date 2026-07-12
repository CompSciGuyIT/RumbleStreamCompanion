namespace RumbleStreamCompanion.Core.Models.Events;

/// <summary>
/// Emitted when the schema monitor detects that the Rumble API response shape has changed —
/// new fields appeared, known fields disappeared, or field types changed.
/// <see cref="OccurredAt"/> is set to the detection time.
/// </summary>
public sealed record ApiSchemaDriftDetected : StreamEvent
{
    /// <summary>Fields present in the current response that were not seen before.</summary>
    public IReadOnlyList<string> AddedFields { get; init; } = [];

    /// <summary>Fields that were previously present but are now absent.</summary>
    public IReadOnlyList<string> RemovedFields { get; init; } = [];

    /// <summary>Fields whose JSON value type has changed.</summary>
    public IReadOnlyList<string> ChangedTypeFields { get; init; } = [];

    /// <summary>API features or subsystems affected by the detected drift.</summary>
    public IReadOnlyList<string> AffectedFeatures { get; init; } = [];

    /// <summary>
    /// An optional snapshot of the raw JSON payload that triggered drift detection,
    /// useful for debugging. May be <see langword="null"/> if payload capture is disabled.
    /// </summary>
    public string? RawPayloadSnapshot { get; init; }

    /// <inheritdoc />
    public override DateTimeOffset OccurredAt { get; init; }
}
