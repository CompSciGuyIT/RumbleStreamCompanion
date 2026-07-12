namespace RumbleStreamCompanion.Core.Models.Events;

/// <summary>
/// Emitted when a new gifted subscription batch appears in the API response.
/// The Rumble API does not provide a timestamp for gifted subs, so
/// <see cref="OccurredAt"/> is set to the detection time.
/// </summary>
public sealed record GiftedSubReceived : StreamEvent
{
    public string PurchasedBy { get; init; } = string.Empty;
    public int TotalGifts { get; init; }
    public int RemainingGifts { get; init; }
    public string? GiftType { get; init; }
    public int VideoId { get; init; }

    /// <inheritdoc />
    public override DateTimeOffset OccurredAt { get; init; }
}
