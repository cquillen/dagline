namespace Dagline;

/// <summary>
/// What a run's snapshots say about its journal. It is fixed when the run starts, so it is given to the
/// <see cref="SnapshotTaker"/> once and not carried on each <see cref="SnapshotChange"/>.
/// </summary>
/// <param name="Info">The journal the run is on, or <see langword="null"/> for a run with no journal.</param>
internal sealed record SnapshotJournal(JournalInfo? Info)
{
    /// <summary>The paths of the earlier successes the run set aside, in declaration order.</summary>
    public IReadOnlyList<NodePath> SetAside { get; init; } = [];

    /// <summary>How many journal paths the run did not find in its graph.</summary>
    public int JournalPathsNotInGraph { get; init; }

    /// <summary>How many of the journal paths not in the graph have not succeeded.</summary>
    public int JournalPathsNotInGraphUnsucceeded { get; init; }
}
