using System.Collections.Frozen;
using System.Runtime.InteropServices;

namespace Dagline;

/// <summary>
/// Takes a run's snapshots one after another, each just after the change it is given: the nodes of each are those of the one
/// before with the change's node changes applied, so changes are taken exactly once each, in the order they were made.
/// </summary>
/// <remarks>
/// <para>
/// The run's step core records each change to a task as it makes it, <see cref="RollUp"/> hands over each changed group as a
/// finished node, and the step core closes the changes recorded so far, with the slots in use, into a
/// <see cref="SnapshotChange"/> with each event. A snapshot is built only when it is taken, so the changes a step has decided
/// cost one small entry for each node an event changed, not a list of every node each, until the step is carried out.
/// </para>
/// <para>
/// The nodes of each snapshot share every chunk but the changed ones with the snapshot before, as <see cref="ChunkedList{T}"/> allows.
/// It is not thread-safe: the step core owns it, and only the run's loop uses it.
/// </para>
/// <para>
/// It knows nothing of the engine's own types: a task's node, the slots in use and the tasks' samples are each handed to it, as a
/// function or a value, so the read model depends on the graph and the snapshot types alone.
/// </para>
/// </remarks>
/// <param name="atTheStart">Every node as it is when the run starts, in declaration order.</param>
/// <param name="positions">The position of each node among the graph's nodes, by path.</param>
/// <param name="limitUses">Reads each change's tally of the slots in use as the max running tasks and each limit, with their sizes.</param>
/// <param name="journal">What every snapshot of the run says about its journal, which is fixed for the run.</param>
/// <param name="nodeAt">
/// The node of the task at a position as it is now, which a change closed after <see cref="Record(int)"/> takes for that task.
/// </param>
/// <param name="sampleVersionAt">
/// The version of the sample of the task at a position (ADR 0015), which changes each time its progress does, so that a sample
/// that has not changed is not read again.
/// </param>
/// <param name="readSampleAt">
/// Reads the progress of the task at a position whole from its sample, which each take lays over every task running in the
/// snapshot it takes, as sampled once for the step the take is part of.
/// </param>
internal sealed class SnapshotTaker(
    IEnumerable<NodeSnapshot> atTheStart,
    FrozenDictionary<NodePath, int> positions,
    LimitUses limitUses,
    SnapshotJournal journal,
    Func<int, NodeSnapshot> nodeAt,
    Func<int, int> sampleVersionAt,
    Func<int, ProgressSample> readSampleAt)
{
    private readonly Queue<NodeChange> _untaken = new();

    // Reused by each take, so taking a snapshot allocates no list of its own for the changes it applies.
    private readonly List<(int Index, NodeSnapshot Element)> _taking = [];

    // Reports that publish no event, such as progress, close no change until the next event or a read of the current snapshot.
    // Keeping only the latest node at each position bounds what they hold to one entry per node, however often a task reports.
    // A task changed by a report is kept as null, and its node is built only when the change is closed.
    private readonly Dictionary<int, NodeSnapshot?> _sinceLastChange = [];
    private ChunkedList<NodeSnapshot> _nodes = ChunkedList<NodeSnapshot>.From(atTheStart);

    // The positions of the tasks running in the last snapshot taken, each with the progress last laid over it and the step that
    // last read its sample, the step that last read every one of them, and those positions as the run's current snapshot reads them.
    private readonly HashSet<int> _sampled = [];
    private ProgressSample[] _laid = [];
    private int[] _readInStep = [];
    private int _steps;
    private int _sweptInStep;
    private int[]? _sampledAsRead = [];

    // Most events take or give back no slot, so their changes share the last tally, and their snapshots what was built from it.
    private (int[] Tally, LimitUse RunningTasks, IReadOnlyDictionary<string, LimitUse> Limits)? _slotsTaken;

    /// <summary>
    /// Records a node as it is after a change, for the next change to close. A later record at the same position before
    /// that close replaces this one.
    /// </summary>
    public void Record(int position, NodeSnapshot node) => _sinceLastChange[position] = node;

    /// <summary>
    /// Records that a task has changed, for the next change to close, which takes the task's node as it is then. A later record
    /// at the same position before that close replaces this one.
    /// </summary>
    public void Record(int position) => _sinceLastChange[position] = null;

    /// <summary>
    /// Closes the node changes recorded since the last change into a new one, with everything else the snapshot holds.
    /// </summary>
    /// <param name="milestones">When the run started, the drain and the stop it has applied, and when and how it ended.</param>
    /// <param name="runCounts">The run's counts as they are now.</param>
    /// <param name="slotTally">
    /// The slots in use now, as <see cref="LimitUses"/> reads a tally, which nothing changes once handed over. A change handed the
    /// same array as the change before shares what its snapshot shows of the slots with that one.
    /// </param>
    public SnapshotChange Close(RunMilestones milestones, TaskCounts runCounts, int[] slotTally)
    {
        foreach (var (position, recorded) in _sinceLastChange)
        {
            _untaken.Enqueue(new NodeChange(position, recorded ?? nodeAt(position)));
        }

        SnapshotChange change = new(_sinceLastChange.Count, milestones, runCounts, slotTally);
        _sinceLastChange.Clear();
        return change;
    }

    /// <summary>
    /// Begins a step: the next take reads the sample of every running task afresh, and each take after it until the next step
    /// lays the progress that take read, so the snapshots of one step's events show one sample of each task (ADR 0015).
    /// </summary>
    public void BeginStep() => _steps++;

    /// <summary>The snapshot just after <paramref name="change"/>, which must be the oldest change not yet taken.</summary>
    public Snapshot Take(SnapshotChange change)
    {
        for (var taken = 0; taken < change.NodeChanges; taken++)
        {
            var (position, node) = _untaken.Dequeue();
            _taking.Add((position, node));
        }

        LayProgressOver();

        _nodes = _nodes.With(CollectionsMarshal.AsSpan(_taking));
        _taking.Clear();

        if (_slotsTaken is not { } slotsTaken || !ReferenceEquals(slotsTaken.Tally, change.SlotsInUse))
        {
            slotsTaken = (change.SlotsInUse, limitUses.RunningTasksIn(change.SlotsInUse), limitUses.LimitsIn(change.SlotsInUse));
            _slotsTaken = slotsTaken;
        }

        var (started, drain, stop, ended, outcome) = change.Milestones;
        return new Snapshot(
            started,
            ended,
            outcome,
            drain,
            stop,
            _nodes,
            positions,
            change.RunCounts,
            slotsTaken.RunningTasks,
            slotsTaken.Limits,
            journal);
    }

    /// <summary>
    /// The positions of the tasks running in the last snapshot taken, whose progress a reader of the run's current snapshot lays
    /// over it. The same array until a task starts or stops running in a snapshot taken.
    /// </summary>
    public int[] Sampled => _sampledAsRead ??= [.. _sampled];

    /// <summary>
    /// Lays the progress of each task running in the snapshot being taken over it, as sampled once for the step. A running task's
    /// node built for this change carries no progress of its own, so it is given its sample: the one read earlier in the step, or
    /// one read now. The first take of a step also reads every other running task's sample and lays those that have changed since
    /// the step before; a later take of the step reads none, so a burst of events costs one sampling. A task stops being sampled
    /// with the first node taken for it that is not running, which carries the progress frozen into its instance as it settled.
    /// </summary>
    private void LayProgressOver()
    {
        if (_laid.Length == 0)
        {
            _laid = new ProgressSample[positions.Count];
            _readInStep = new int[positions.Count];
        }

        for (var i = 0; i < _taking.Count; i++)
        {
            var (position, node) = _taking[i];
            if (node.IsGroup)
            {
                continue;
            }

            if (node.Status is not NodeStatus.Running)
            {
                StopSampling(position);
                continue;
            }

            if (_sampled.Add(position))
            {
                _sampledAsRead = null;
            }

            if (_readInStep[position] != _steps)
            {
                _readInStep[position] = _steps;
                ReadSample(position);
            }

            _taking[i] = (position, node.WithProgress(_laid[position]));
        }

        if (_sweptInStep == _steps)
        {
            return;
        }

        _sweptInStep = _steps;
        foreach (var position in _sampled)
        {
            if (_readInStep[position] == _steps)
            {
                continue;
            }

            _readInStep[position] = _steps;
            if (ReadSample(position))
            {
                var node = _nodes[position];
                var laid = node.WithProgress(_laid[position]);

                // A sample can change its version and come back to the progress the node shows: the node stays, and its chunk with it.
                if (!ReferenceEquals(laid, node))
                {
                    _taking.Add((position, laid));
                }
            }
        }
    }

    /// <summary>Reads the sample of the task at <paramref name="position"/>, unless it has not changed since it was last read.</summary>
    /// <returns>Whether it had changed.</returns>
    private bool ReadSample(int position)
    {
        if (sampleVersionAt(position) == _laid[position].Version)
        {
            return false;
        }

        _laid[position] = readSampleAt(position);
        return true;
    }

    private void StopSampling(int position)
    {
        if (_sampled.Remove(position))
        {
            _sampledAsRead = null;
        }
    }
}
