using RumbleStreamCompanion.Core.Models.Events;
using RumbleStreamCompanion.Core.Models.RumbleApi;

namespace RumbleStreamCompanion.Core.Interfaces;

/// <summary>
/// Compares two successive API responses and produces the set of normalized
/// <see cref="StreamEvent"/> objects that represent what changed.
/// </summary>
public interface IEventDiffService
{
    /// <summary>
    /// Diffs <paramref name="current"/> against <paramref name="previous"/> and returns
    /// the events that represent the delta. When <paramref name="previous"/> is
    /// <see langword="null"/> the comparison is treated as the first poll.
    /// </summary>
    IReadOnlyList<StreamEvent> Diff(
        RumbleLivestreamResponse current,
        RumbleLivestreamResponse? previous);
}
