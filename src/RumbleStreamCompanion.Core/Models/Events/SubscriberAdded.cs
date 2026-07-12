namespace RumbleStreamCompanion.Core.Models.Events;

/// <summary>
/// Emitted when a new subscriber appears in the recent-subscribers list.
/// <see cref="OccurredAt"/> equals <see cref="SubscribedOn"/> from the API payload.
/// <see cref="AmountDollars"/> is normalized to <see cref="decimal"/> from the wire <see cref="int"/>.
/// </summary>
public sealed record SubscriberAdded : StreamEvent
{
    public string Username { get; init; } = string.Empty;
    public int AmountCents { get; init; }

    /// <summary>Normalized from the wire <c>int</c> value.</summary>
    public decimal AmountDollars { get; init; }

    public DateTimeOffset SubscribedOn { get; init; }

    /// <inheritdoc />
    public override DateTimeOffset OccurredAt
    {
        get => SubscribedOn;
        init => SubscribedOn = value;
    }
}
