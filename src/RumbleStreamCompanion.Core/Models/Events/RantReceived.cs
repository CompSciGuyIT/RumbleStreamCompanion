namespace RumbleStreamCompanion.Core.Models.Events;

/// <summary>
/// Emitted when a new rant (paid message) is detected in the API response.
/// <see cref="OccurredAt"/> is set from the rant's <c>created_on</c> wire timestamp.
/// <see cref="AmountDollars"/> is normalized to <see cref="decimal"/> from the wire <see cref="int"/>.
/// </summary>
public sealed record RantReceived : StreamEvent
{
    public string Username { get; init; } = string.Empty;
    public IReadOnlyList<string> Badges { get; init; } = [];
    public int AmountCents { get; init; }

    /// <summary>Normalized from the wire <c>int</c> value.</summary>
    public decimal AmountDollars { get; init; }

    public string Message { get; init; } = string.Empty;
    public DateTimeOffset? ExpiresOn { get; init; }

    /// <inheritdoc />
    public override DateTimeOffset OccurredAt { get; init; }
}
