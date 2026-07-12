using Microsoft.Extensions.Logging;
using RumbleStreamCompanion.Core.Interfaces;

namespace RumbleStreamCompanion.Obs;

/// <summary>
/// No-op implementation of <see cref="IObsBridge"/> used when OBS integration is disabled
/// (i.e. <c>Obs:Enabled</c> is <see langword="false"/> in configuration).
/// All calls are silently swallowed so that upstream callers (e.g. AlertEngine) never
/// need null checks.
/// </summary>
public sealed class NullObsBridge : IObsBridge
{
    private readonly ILogger<NullObsBridge> _logger;

    public NullObsBridge(ILogger<NullObsBridge> logger)
    {
        _logger = logger;
        _logger.LogInformation("OBS bridge is disabled. All OBS actions will be silently skipped.");
    }

    /// <summary>Returns <see langword="false"/> — never connected.</summary>
    public bool IsConnected => false;

    /// <inheritdoc />
    public Task ExecuteAsync(string actionName, string targetName, CancellationToken cancellationToken)
    {
        _logger.LogDebug(
            "NullObsBridge: swallowed action {ActionName} targeting {TargetName}",
            actionName, targetName);

        return Task.CompletedTask;
    }
}
