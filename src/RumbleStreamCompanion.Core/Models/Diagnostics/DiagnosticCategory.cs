namespace RumbleStreamCompanion.Core.Models.Diagnostics;

/// <summary>
/// Classifies the source or nature of a diagnostic entry.
/// </summary>
public enum DiagnosticCategory
{
    Network,
    Parse,
    RateLimit,
    HttpStatus,
    SchemaDrift,
    FeatureDegraded,
    WatchdogAlert,
    ConnectionLost,
    ConnectionRestored
}
