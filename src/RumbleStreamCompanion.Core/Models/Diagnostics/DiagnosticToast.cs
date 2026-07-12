namespace RumbleStreamCompanion.Core.Models.Diagnostics;

/// <summary>
/// A transient diagnostic notification suitable for display in the UI overlay or dashboard.
/// </summary>
public sealed record DiagnosticToast
{
    public DiagnosticSeverity Severity { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;

    /// <summary>
    /// Seconds after which the toast should be automatically dismissed.
    /// <see langword="null"/> means the toast persists until manually dismissed.
    /// </summary>
    public int? AutoDismissSeconds { get; init; }

    /// <summary>Unique identifier for this toast instance.</summary>
    public string Id { get; init; } = string.Empty;
}
