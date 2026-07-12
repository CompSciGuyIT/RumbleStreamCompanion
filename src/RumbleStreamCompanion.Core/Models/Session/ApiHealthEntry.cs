using RumbleStreamCompanion.Core.Models.Diagnostics;

namespace RumbleStreamCompanion.Core.Models.Session;

/// <summary>
/// An immutable log entry describing an API health event recorded during a session.
/// These entries are appended to <see cref="SessionState.ErrorLog"/>.
/// </summary>
public sealed record ApiHealthEntry
{
    public DateTimeOffset Timestamp { get; init; }
    public DiagnosticSeverity Severity { get; init; }
    public DiagnosticCategory Category { get; init; }
    public string Message { get; init; } = string.Empty;

    /// <summary>The HTTP status code associated with this entry, if applicable.</summary>
    public int? HttpStatusCode { get; init; }

    public IReadOnlyList<string> AffectedFeatures { get; init; } = [];

    /// <summary>
    /// Indicates whether the condition that triggered this entry has since been resolved.
    /// </summary>
    public bool Resolved { get; init; }
}
