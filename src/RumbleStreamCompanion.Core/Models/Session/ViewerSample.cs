namespace RumbleStreamCompanion.Core.Models.Session;

/// <summary>
/// An immutable snapshot of the viewer count at a specific point in time.
/// </summary>
public sealed record ViewerSample
{
    public int Value { get; init; }
    public DateTimeOffset SampledAt { get; init; }
}
