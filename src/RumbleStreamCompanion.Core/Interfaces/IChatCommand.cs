using RumbleStreamCompanion.Core.Models.Events;

namespace RumbleStreamCompanion.Core.Interfaces;

/// <summary>
/// A chat command (e.g. <c>!uptime</c>). Implementations are registered as singletons and
/// discovered by <c>ChatCommandEngine</c>, keyed by <see cref="Name"/>.
/// </summary>
public interface IChatCommand
{
    /// <summary>Canonical command name without prefix, lowercase (e.g. "uptime").</summary>
    string Name { get; }

    /// <summary>One-line help text (used by README and a future !help).</summary>
    string Description { get; }

    /// <summary>
    /// When true the engine only executes for users whose badges intersect
    /// <c>ChatCommands:ModeratorBadges</c>.
    /// </summary>
    bool ModOnly { get; }

    /// <summary>
    /// Execute the command; return response text for overlay display, or null/empty for
    /// no response (which also does not arm the command's cooldown).
    /// </summary>
    Task<string?> ExecuteAsync(ChatMessageReceived message, string args, CancellationToken cancellationToken);
}
