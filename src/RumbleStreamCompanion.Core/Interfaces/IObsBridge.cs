namespace RumbleStreamCompanion.Core.Interfaces;

/// <summary>
/// Sends commands to OBS Studio via the OBS WebSocket protocol.
/// </summary>
public interface IObsBridge
{
    /// <summary>
    /// Executes a named OBS action (e.g. <c>"SetCurrentProgramScene"</c>) targeting
    /// a specific scene or source (<paramref name="targetName"/>).
    /// </summary>
    Task ExecuteAsync(string actionName, string targetName, CancellationToken cancellationToken);
}
