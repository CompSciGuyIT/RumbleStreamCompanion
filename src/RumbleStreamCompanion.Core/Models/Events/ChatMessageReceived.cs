namespace RumbleStreamCompanion.Core.Models.Events;

/// <summary>
/// Emitted when a new chat message is detected in the API response.
/// <see cref="OccurredAt"/> is set from the message's <c>created_on</c> wire timestamp.
/// </summary>
public sealed record ChatMessageReceived : StreamEvent
{
    public string Username { get; init; } = string.Empty;
    public IReadOnlyList<string> Badges { get; init; } = [];
    public string Text { get; init; } = string.Empty;

    /// <inheritdoc />
    public override DateTimeOffset OccurredAt { get; init; }
}
