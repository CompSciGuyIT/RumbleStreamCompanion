namespace RumbleStreamCompanion.Core.Models.Events;

/// <summary>
/// Abstract base record for all normalized stream events emitted by the diff engine.
/// Every event carries the timestamp at which it logically occurred.
/// </summary>
public abstract record StreamEvent
{
    /// <summary>
    /// The point in time at which this event logically occurred.
    /// For events with a wire timestamp this is taken from the API payload;
    /// for detection-time events this is set to <see cref="DateTimeOffset.UtcNow"/>
    /// at the moment the diff engine produces the event.
    /// </summary>
    public abstract DateTimeOffset OccurredAt { get; init; }
}
