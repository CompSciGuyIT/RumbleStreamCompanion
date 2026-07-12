namespace RumbleStreamCompanion.Core.Models.Events;

/// <summary>
/// Emitted when a new follower appears in the recent-followers list.
/// <see cref="OccurredAt"/> equals <see cref="FollowedOn"/> from the API payload.
/// </summary>
public sealed record FollowerAdded : StreamEvent
{
    public string Username { get; init; } = string.Empty;
    public DateTimeOffset FollowedOn { get; init; }

    /// <inheritdoc />
    public override DateTimeOffset OccurredAt
    {
        get => FollowedOn;
        init => FollowedOn = value;
    }
}
