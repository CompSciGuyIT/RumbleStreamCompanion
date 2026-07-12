using RumbleStreamCompanion.Core.Models.Session;

namespace RumbleStreamCompanion.Core.Interfaces;

/// <summary>
/// Generates end-of-stream reports and flushes partial/interim reports to disk.
/// </summary>
public interface IReportService
{
    /// <summary>
    /// Generates a full report for the given <paramref name="session"/> and returns
    /// the path to the written report file.
    /// </summary>
    Task<string> GenerateReportAsync(SessionState session, CancellationToken cancellationToken);

    /// <summary>
    /// Writes a partial (mid-session) snapshot of <paramref name="session"/> to disk.
    /// Used for crash recovery and live progress persistence.
    /// </summary>
    Task FlushPartialReportAsync(SessionState session, CancellationToken cancellationToken);
}
