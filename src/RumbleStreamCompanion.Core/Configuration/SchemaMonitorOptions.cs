namespace RumbleStreamCompanion.Core.Configuration;

/// <summary>
/// Configuration for the schema drift monitor.
/// Bind from the <c>appsettings.json</c> section named <see cref="SectionName"/>.
/// </summary>
public sealed class SchemaMonitorOptions
{
    public const string SectionName = "SchemaMonitor";

    /// <summary>
    /// Directory where raw API payload snapshots are saved when drift is detected.
    /// Relative paths are resolved from the application working directory.
    /// </summary>
    public string SnapshotDirectory { get; set; } = "./api-snapshots";
}
