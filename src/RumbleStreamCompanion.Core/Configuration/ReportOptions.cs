namespace RumbleStreamCompanion.Core.Configuration;

/// <summary>
/// Configuration for session report generation and persistence.
/// Bind from the <c>appsettings.json</c> section named <see cref="SectionName"/>.
/// </summary>
public sealed class ReportOptions
{
    public const string SectionName = "Report";

    /// <summary>Directory where report files are written. Relative or absolute path.</summary>
    public string OutputDirectory { get; set; } = "./reports";

    /// <summary>
    /// Report format specifier. Supported values: <c>"json"</c>, <c>"markdown"</c>,
    /// <c>"json+markdown"</c> (produces both files).
    /// </summary>
    public string Format { get; set; } = "json+markdown";

    /// <summary>
    /// When <see langword="true"/>, a full report is automatically generated and saved
    /// when a stream end is detected.
    /// </summary>
    public bool AutoSaveOnStreamEnd { get; set; } = true;
}
