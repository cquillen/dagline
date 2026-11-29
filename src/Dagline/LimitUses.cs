using System.Collections.Immutable;
using System.Collections.ObjectModel;

namespace Dagline;

/// <summary>
/// Reads a tally of the slots in use as the max running tasks and each limit the graph names, each with its size. A tally holds
/// the max running tasks' slots in use first, then each limit's, in the order the graph first names them.
/// </summary>
/// <param name="limitNames">Every limit the graph names, as <see cref="Graph.LimitNames"/> gives them.</param>
/// <param name="sizes">The max running tasks and the size of each of those limits.</param>
internal sealed class LimitUses(ImmutableArray<LimitName> limitNames, LimitSizes sizes)
{
    /// <summary>The max running tasks with its size and the slots in use that <paramref name="tally"/> holds.</summary>
    public LimitUse RunningTasksIn(ReadOnlySpan<int> tally) => new(sizes.MaxRunningTasks, tally[0]);

    /// <summary>
    /// Each limit the graph names with its size and the slots in use that <paramref name="tally"/> holds, in the order the graph
    /// first names them.
    /// </summary>
    public ReadOnlyDictionary<string, LimitUse> LimitsIn(ReadOnlySpan<int> tally)
    {
        // A loop, not LINQ: a run takes one of these for every event, and LINQ's delegate and iterator cost more than the dictionary.
        var limits = new Dictionary<string, LimitUse>(limitNames.Length, LimitName.TextComparer);
        for (var limit = 0; limit < limitNames.Length; limit++)
        {
            limits.Add(limitNames[limit].Text, new LimitUse(sizes.Limits[limit], tally[1 + limit]));
        }

        return new(limits);
    }
}
