namespace RumbleStreamCompanion.Core.Models.Session;

/// <summary>
/// An immutable computed summary of a stream session's key performance indicators.
/// Generated on demand from <see cref="SessionState"/>.
/// </summary>
public sealed record SessionStats
{
    public TimeSpan Duration { get; init; }
    public int FollowersGained { get; init; }
    public int SubscribersGained { get; init; }
    public int GiftedSubsCount { get; init; }
    public decimal TotalRantDollars { get; init; }
    public int RantCount { get; init; }
    public int CurrentViewers { get; init; }
    public int PeakViewers { get; init; }
    public int HypeCount { get; init; }
    public double AverageViewers { get; init; }
    public int TotalEvents { get; init; }
}
