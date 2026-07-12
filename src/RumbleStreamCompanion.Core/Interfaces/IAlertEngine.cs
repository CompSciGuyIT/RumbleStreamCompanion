using RumbleStreamCompanion.Core.Models.Events;

namespace RumbleStreamCompanion.Core.Interfaces;

/// <summary>
/// Evaluates incoming <see cref="StreamEvent"/> objects against configured alert rules
/// and triggers the appropriate overlay and/or OBS actions.
/// </summary>
public interface IAlertEngine
{
    /// <summary>
    /// Evaluates <paramref name="streamEvent"/> against all enabled alert rules and
    /// dispatches any matching alert actions (overlay push + OBS automation).
    /// Implementations must not throw; each dispatch step handles its own errors
    /// internally and logs them.
    /// </summary>
    Task EvaluateAsync(StreamEvent streamEvent, CancellationToken cancellationToken);
}
