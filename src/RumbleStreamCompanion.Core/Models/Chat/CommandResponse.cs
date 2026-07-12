namespace RumbleStreamCompanion.Core.Models.Chat;

/// <summary>
/// The response produced by a chat command, pushed to overlays + dashboard over the
/// WebSocket. The Rumble API is read-only, so responses never appear in Rumble chat —
/// only on the local overlays/dashboard.
/// </summary>
public sealed record CommandResponse
{
    /// <summary>Canonical lowercase command name, without the prefix.</summary>
    public required string Command { get; init; }

    /// <summary>The chat username that invoked the command.</summary>
    public required string RequestedBy { get; init; }

    /// <summary>The response line rendered on overlays.</summary>
    public required string Text { get; init; }

    /// <summary>When the command executed.</summary>
    public required DateTimeOffset OccurredAt { get; init; }
}
