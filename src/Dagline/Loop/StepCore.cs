using System.Diagnostics;

namespace Dagline;

/// <summary>
/// Every decision of one run (ADR 0015): it takes one input and the time the loop read for it, and answers with
/// the effects that input caused, in the order the loop is to carry them out. The loop decides nothing.
/// </summary>
/// <remarks>
/// <para>
/// It has no thread, no clock and no await, and is given one input at a time by the loop alone. It owns the task instances, the
/// ready tasks, the slots, the held tasks, the roll-up, the snapshots and the tasks' checkpoints, and where the run is in its life.
/// </para>
/// <para>
/// A record is always the last effect of its list. What follows the write is kept in <see cref="_afterWrite"/>, and the core then
/// takes no input but the write's result, <see cref="InputKind.Written"/>, which the loop gives it next, ahead of anything in the
/// inbox; only then does it decide what follows. With no journal there is nothing to write, and what follows is decided in the same
/// call. So a run behaves the same with and without a journal, apart from the writes. A step's events share the time of the input
/// that began it, the events decided after a write included.
/// </para>
/// <para>
/// An event whose change a write records, a task's start or its settle, is published once that write has landed: its change is
/// closed as it is decided, so its snapshot is as of that instant, and its publish is held until the write's result. Any other
/// event decided before a write is published before it.
/// </para>
/// <para>
/// Each event's snapshot is built by the loop as it publishes the event, from the change the event carries, never for every event
/// of a step beforehand: a step that makes twenty thousand tasks ready would otherwise hold twenty thousand snapshots.
/// </para>
/// <para>
/// A write that fails is never tried again, and nothing more is written. What it held back is decided as though it had landed,
/// except that nothing starts: Dagline applies a stop, unless one has been applied, where the tasks that fit would have started,
/// and the run ends unrecorded, with no end entry. A failed start is undone, and its task stays ready. A failed save is refused,
/// then the stop applied. Only a failed end entry, the last write, leaves the run the outcome it reached, with the error beside it.
/// </para>
/// </remarks>
internal sealed class StepCore
{
    // What follows the write under way. Nothing while none is.
    private enum AfterWrite
    {
        Nothing,
        RunStart,
        Settles,
        Starts,
        End,
        Save,
    }

    // Where the run is in its life, as its milestones say: the one answer to "may anything start?" and "has the run ended?".
    private enum Life
    {
        Running,
        Draining,
        Stopping,
        Ended,
    }

    private readonly Graph _graph;
    private readonly ISnapshotSource _source;
    private readonly RollUp _rollUp;
    private readonly UnmetDependencies _dependencies;
    private readonly SortedSet<int> _ready = [];
    private readonly HeldTasks _held;
    private readonly TaskInstance?[] _instances;
    private readonly Slots _slots;
    private readonly SnapshotTaker _snapshots;
    private readonly List<Effect> _effects = [];
    private readonly bool _onAJournal;
    private readonly int _maxRunningTasks;
    private readonly TimeSpan _gracePeriod;
    private readonly Dictionary<string, int> _limits;
    private readonly string _user;
    private readonly string _machine;
    private readonly Continuation _continuation;

    // The tasks running now, whose samples' counts beyond the kept are taken as each change is closed.
    private readonly HashSet<int> _running = [];

    // Reused at every settle, so working out what follows from it allocates no collection of its own.
    private readonly List<BuiltTask> _becomingReady = [];
    private readonly List<BuiltTask> _blocked = [];
    private readonly Func<BuiltTask, bool> _isPending;

    // What the write under way holds back: the publishes of the events it records, whose changes are already closed, the tasks it settles, and the
    // tasks whose bodies start once it lands.
    private readonly List<Effect> _heldEvents = [];
    private readonly List<BuiltTask> _settling = [];
    private readonly List<BuiltTask> _starting = [];

    // The entries of the settles and the starts, made for every task: refilled for each write, which the loop makes before the next
    // input is applied.
    private readonly List<JournalEntry> _entries = [];

    // The checkpoint save whose entry the write under way records, and its task.
    private (BuiltTask Task, CheckpointSave Save)? _saving;

    private AfterWrite _afterWrite;

    // The file system's failure of the first write that failed: from then on nothing is written, and nothing starts.
    private Exception? _writeFailure;
    private bool _stoppedBeforeTheStart;
    private DateTimeOffset _now;

    // The run's life, which readers see on the snapshot. Its outcome is unrecorded when a write failed before the run ended, and
    // otherwise the one reached by the rule.
    private RunMilestones _milestones = new(Started: default, Drain: null, Stop: null, Ended: null, Outcome: null);

    /// <param name="graph">The graph the run runs.</param>
    /// <param name="settings">
    /// The settings of the run: the sizes of its slots, its grace period, and the user and machine its start records.
    /// </param>
    /// <param name="journal">
    /// The journal the run is on, as it was folded when opened, or <see langword="null"/> for a run with no journal. What the run
    /// takes from it is decided here, once, before the run starts: a task it holds as an earlier success begins succeeded and is
    /// never made ready, the earlier successes the <em>after</em> rule sets aside run again, and the journal's paths not in the
    /// graph are counted (<see cref="Continuation"/>).
    /// </param>
    /// <param name="source">The source of snapshots that <see cref="RunStarted"/> hands to reporters.</param>
    /// <param name="samples">The tasks' samples, which the run's current snapshot reads too; a new set when none is given.</param>
    public StepCore(Graph graph, RunSettings settings, JournalFold? journal, ISnapshotSource source, TaskSamples? samples = null)
    {
        _graph = graph;
        _source = source;
        _onAJournal = journal is not null;
        _continuation = new Continuation(graph, journal);
        _maxRunningTasks = settings.Sizes.MaxRunningTasks;
        _gracePeriod = settings.GracePeriod;
        _user = settings.User;
        _machine = settings.Machine;
        _limits = graph.LimitNames
            .Zip(settings.Sizes.Limits)
            .ToDictionary(limit => limit.First.Text, limit => limit.Second, LimitName.TextComparer);
        _slots = new Slots(settings.Sizes);
        _held = new HeldTasks(graph, _slots);
        _dependencies = new UnmetDependencies(graph);
        _isPending = task => InstanceOf(task).Status is NodeStatus.Pending;
        _instances = new TaskInstance?[graph.Nodes.Length];
        Samples = samples ?? new TaskSamples(graph);
        var atTheStart = new NodeSnapshot?[graph.Nodes.Length];
        var checkpointsAtTheStart = new string[graph.Nodes.Length];
        foreach (var task in graph.Tasks)
        {
            TaskInstance instance;
            if (_continuation.EarlierSuccessOf(task) is { } recorded)
            {
                instance = TaskInstance.EarlierSuccess(task, recorded);
                checkpointsAtTheStart[task.Position] = "";
            }
            else
            {
                instance = new TaskInstance(task);
                checkpointsAtTheStart[task.Position] = journal?.CheckpointAt(task.Path) ?? "";
            }

            _instances[task.Position] = instance;
            atTheStart[task.Position] = instance.ToNodeSnapshot();
        }

        Checkpoints = new TaskCheckpoints(graph, task => checkpointsAtTheStart[task.Position]);

        _rollUp = new RollUp(graph, atTheStart);
        _snapshots = new SnapshotTaker(
            graph.Nodes.Select(node => atTheStart[node.Position] ?? _rollUp.SnapshotOf((BuiltGroup)node)),
            graph.Positions,
            new LimitUses(graph.LimitNames, settings.Sizes),
            new SnapshotJournal(journal?.NextRun)
            {
                SetAside = [.. _continuation.SetAside.Select(task => task.Path)],
                JournalPathsNotInGraph = _continuation.PathsNotInGraph,
                JournalPathsNotInGraphUnsucceeded = _continuation.PathsNotInGraphUnsucceeded,
            },
            position => _instances[position]!.ToNodeSnapshot(),
            position => Samples[position].Version,
            position => Samples[position].Read());
    }

    /// <summary>
    /// The sample of each task: its progress and its counts beyond the kept, which its context writes from the task's own threads,
    /// and which the core reads as it builds a snapshot.
    /// </summary>
    public TaskSamples Samples { get; }

    /// <summary>
    /// The positions of the tasks running in the last snapshot built, whose progress a reader of the current snapshot lays over it.
    /// </summary>
    public int[] Sampled => _snapshots.Sampled;

    /// <summary>
    /// The checkpoint of each task, in its one home: before the run starts, what a continued journal hands back, or empty, and empty
    /// for an earlier success. The core alone writes it, as each save is made and before the effect that answers the save; a task's
    /// context reads it back from the body's threads.
    /// </summary>
    public TaskCheckpoints Checkpoints { get; }

    /// <summary>How many times the run has tried to take the slots of a ready task so far, as <see cref="Slots.Tries"/> counts them.</summary>
    public int SlotTries => _slots.Tries;

    // Nothing reads it before the start is applied, the first input of every run.
    private Life LifeNow => _milestones switch
    {
        { Ended: not null } => Life.Ended,
        { Stop: not null } => Life.Stopping,
        { Drain: not null } => Life.Draining,
        _ => Life.Running,
    };

    private bool HasEnded => LifeNow is Life.Ended;

    private bool HasStopped => LifeNow is Life.Stopping;

    // A drain or a stop: either one starts nothing more, ends the run once nothing is running, and makes its outcome stopped.
    private bool IsEndingEarly => LifeNow is Life.Draining or Life.Stopping;

    private bool NothingIsRunning => _rollUp.InRun(NodeStatus.Running) == 0;

    /// <summary>
    /// Applies one input and answers with its effects, in order. The list is reused, as is the list of entries a record of
    /// settles or starts carries: each holds until the next call. An input that is not a write's result begins a step, and the
    /// snapshots of the step's events show each running task's progress as sampled once for the step, at the first of them.
    /// </summary>
    /// <param name="input">The input. While a write is under way, the only input allowed is its result.</param>
    /// <param name="now">
    /// When the loop took the input. The result of a write continues the step the write is part of, which keeps its time, so the
    /// time given with it is not read, nor is the time of an input that is not <see cref="Input.IsTimed"/>.
    /// </param>
    /// <exception cref="InvalidOperationException">
    /// The input is not one the core takes now: a fault in Dagline, which faults the run.
    /// </exception>
    public IReadOnlyList<Effect> Apply(in Input input, DateTimeOffset now)
    {
        _effects.Clear();
        if (_afterWrite is not AfterWrite.Nothing)
        {
            Written(input);
            return _effects;
        }

        _snapshots.BeginStep();

        // A save is answered whenever it comes, so that a task never waits for ever: after the end it is refused.
        if (HasEnded && input.Kind is not InputKind.CheckpointSave)
        {
            return _effects;
        }

        if (input.IsTimed)
        {
            _now = now;
        }
        switch (input.Kind)
        {
            case InputKind.Start:
                Start(input.StoppedBeforeTheStart);
                break;
            case InputKind.BodyEnded:
                BodyEnded(input.Task!, input.Ended);
                break;
            case InputKind.WarningKept:
                Report(input.Task!, InstanceOf(input.Task!).Warn(input.Text!, _now));
                break;
            case InputKind.WaitOpened:
                Report(input.Task!, InstanceOf(input.Task!).OpenWaitingScope(input.Text, _now));
                break;
            case InputKind.WaitClosed:
                Report(input.Task!, InstanceOf(input.Task!).CloseWaitingScope(_now));
                break;
            case InputKind.MessageSet:
                Report(input.Task!, InstanceOf(input.Task!).SetMessage(input.Text!));
                break;
            case InputKind.DetailKept:
                Report(input.Task!, InstanceOf(input.Task!).AddDetail(input.Lines));
                break;
            case InputKind.FailureReported:
                Report(input.Task!, InstanceOf(input.Task!).Fail(input.Failed.Message, input.Failed.Lines));
                break;
            case InputKind.CountsBeyondKeptChanged:
                CountsBeyondKeptChanged(input.Task!);
                break;
            case InputKind.CheckpointSave:
                SaveCheckpoint(input.Task!, input.Save);
                break;
            case InputKind.Drain:
                Drain();
                break;
            case InputKind.Stop:
                Stop(input.Requester, StopReason.AppAsked);
                break;
            case InputKind.GracePeriodOver:
                LetGo();
                break;
            default:
                throw new InvalidOperationException($"The step core does not take the input {input.Kind}.");
        }

        return _effects;
    }

    /// <summary>
    /// The snapshot of the run just after the event of a <see cref="EffectKind.Publish"/>. The loop builds each as it publishes the
    /// event, in the order the effects give them, since each is built on the one before.
    /// </summary>
    public Snapshot SnapshotAfter(SnapshotChange change) => _snapshots.Take(change);

    /// <summary>
    /// The run as it is now, with every running task's progress sampled afresh. The snapshot of every event published so far must
    /// have been built first.
    /// </summary>
    public Snapshot TakeSnapshot()
    {
        _snapshots.BeginStep();
        return _snapshots.Take(ChangeSinceLastEvent());
    }

    /// <summary>
    /// The run starts: its start is recorded with its set-asides, flushed, then published, and the tasks with no dependency become
    /// ready and those that fit start. A stop already asked for is applied once the tasks have become ready and before any starts,
    /// so none does.
    /// </summary>
    private void Start(bool stopped)
    {
        _stoppedBeforeTheStart = stopped;
        _milestones = _milestones with { Started = _now };
        Record(EntriesOfTheStart(), JournalFlush.ToDisk, AfterWrite.RunStart);
    }

    /// <summary>
    /// The run's start, with the counts of the journal's paths not in the graph, then an entry for each earlier success it sets
    /// aside, in declaration order: so each set-aside is on disk before any task starts.
    /// </summary>
    private List<JournalEntry> EntriesOfTheStart()
    {
        List<JournalEntry> entries =
        [
            new RunStartedEntry(
                _now,
                _user,
                _machine,
                _maxRunningTasks,
                _limits,
                _continuation.PathsNotInGraph,
                _continuation.PathsNotInGraphUnsucceeded),
        ];
        foreach (var task in _continuation.SetAside)
        {
            entries.Add(new SetAsideEntry(task.Path.ToString(), _now));
        }

        return entries;
    }

    /// <summary>
    /// The run's start is written: it is published, then each node already settled tells its dependents, the tasks whose
    /// dependencies are all met become ready, the groups settled so far are announced, and the ready tasks that fit start. A stop
    /// asked for before the start is applied in their place, through <see cref="Stop"/> like any later stop: nothing is running
    /// yet, so the run ends.
    /// </summary>
    private void AfterTheRunStartIsWritten()
    {
        Publish(new RunStarted(_now, _source));
        foreach (var node in _graph.Nodes)
        {
            var status = StatusAt(node.Position);
            if (status.IsSettled())
            {
                _dependencies.Settled(node.Position, status, _becomingReady);
            }
        }

        // A task with no dependency is told by no node; one whose last dependency a settled node met is in the list already.
        foreach (var task in _graph.Tasks)
        {
            if (task.Upstreams.IsEmpty)
            {
                _becomingReady.Add(task);
            }
        }

        MakeReady();
        AnnounceSettledGroups(_rollUp.TakeSettled());
        if (_stoppedBeforeTheStart)
        {
            Stop(StopRequester.App, StopReason.AppAsked);
            return;
        }

        StartWhatFits();
    }

    /// <summary>
    /// A task's body has ended: the task settles, and its settle is recorded, flushed, before it is published and before what
    /// follows from it is decided. A task that is not running gives nothing.
    /// </summary>
    private void BodyEnded(BuiltTask task, BodyEnding ended)
    {
        FreezeSampleOf(task);

        var changes = InstanceOf(task).Settle(ended, afterAStop: HasStopped, _now);
        if (changes.Count == 0)
        {
            return;
        }

        _entries.Clear();
        Settle(task, changes, _entries);
        if (InstanceOf(task).Status is NodeStatus.Failed)
        {
            Block(task, _entries);
        }

        Record(_entries, JournalFlush.ToDisk, AfterWrite.Settles);
    }

    /// <summary>
    /// Freezes the sample of a running task that is about to stop running, and takes what it holds into the task's instance, so
    /// that the node of its settle, and every snapshot after it, shows its progress as it was then. Nothing the task reports from
    /// now on changes it. A task that is not running is left as it is.
    /// </summary>
    private void FreezeSampleOf(BuiltTask task)
    {
        var instance = InstanceOf(task);
        if (instance.Status is not NodeStatus.Running)
        {
            return;
        }

        var sample = Samples[task];
        instance.TakeProgress(sample.Freeze());
        instance.TakeCountsBeyondKept(sample.TakeCountsBeyondKept());
        _running.Remove(task.Position);
    }

    /// <summary>
    /// Takes each running task's counts beyond the kept from its sample into its instance and the roll-up, so that the change being
    /// closed shows the task's warning count and its groups' as one. Only the loop applies these counts, as it builds a snapshot.
    /// </summary>
    private void TakeCountsBeyondKept()
    {
        foreach (var position in _running)
        {
            if (_instances[position]!.TakeCountsBeyondKept(Samples[position].TakeCountsBeyondKept()))
            {
                Apply(_graph.TaskAt(position), new TaskChange(Task: null, Event: null));
            }
        }
    }

    /// <summary>
    /// A running task has counted beyond the kept since its counts were last taken: the current snapshot is marked out of date, and
    /// the loop's rebuild of it, once the inbox is empty, takes the counts. A task that is not running gives nothing.
    /// </summary>
    private void CountsBeyondKeptChanged(BuiltTask task)
    {
        if (InstanceOf(task).Status is NodeStatus.Running)
        {
            _effects.Add(Effect.MarkCurrentOutOfDate);
        }
    }

    /// <summary>
    /// Applies what a task reported: published when it is an event, and otherwise marking the current snapshot as out of date. A
    /// report on a task that is not running changes nothing, and gives nothing.
    /// </summary>
    private void Report(BuiltTask task, TaskChange? reported)
    {
        if (reported is not { } change)
        {
            return;
        }

        Apply(task, change);
        if (change.Event is { } produced)
        {
            Publish(produced);
        }
        else
        {
            _effects.Add(Effect.MarkCurrentOutOfDate);
        }
    }

    /// <summary>
    /// Gives back the slots of a task that has just settled and applies the changes its instance made in settling, holding their
    /// events for the write that records the settle.
    /// </summary>
    private void Settle(BuiltTask task, IReadOnlyList<TaskChange> changes, List<JournalEntry> entries)
    {
        GiveBackTheSlotsOf(task);
        foreach (var change in changes)
        {
            ApplyAndHold(task, change, entries);
        }

        _settling.Add(task);
    }

    private void GiveBackTheSlotsOf(BuiltTask task)
    {
        _slots.GiveBack(task);
        foreach (var limit in task.HeldLimits)
        {
            _held.LimitGivenBack(limit);
        }
    }

    /// <summary>
    /// Applies a change that the write under way records, holding its event for that write, and adds the entry of a settle.
    /// </summary>
    private void ApplyAndHold(BuiltTask task, TaskChange change, List<JournalEntry> entries)
    {
        Apply(task, change);
        if (change.Event is { } produced)
        {
            Hold(produced);
        }

        if (_onAJournal && change.Event is TaskStatusChanged moved && moved.To.IsSettled())
        {
            entries.Add(TaskSettledEntry.Of(moved.Node, _now));
        }
    }

    /// <summary>
    /// Blocks every pending task the failure of <paramref name="failed"/> reaches, as <see cref="UnmetDependencies.Failed"/> finds
    /// them, in declaration order. Each records the failed task as its cause, and its settle is held for the write that records the
    /// failure.
    /// </summary>
    private void Block(BuiltTask failed, List<JournalEntry> entries)
    {
        _dependencies.Failed(failed, _isPending, _blocked);
        foreach (var task in _blocked)
        {
            ApplyAndHold(task, InstanceOf(task).Block(failed.Path, _now), entries);
            _settling.Add(task);
        }

        _blocked.Clear();
    }

    /// <summary>
    /// The settles are on disk: they are published, then each settled task and each group they settled tells its dependents, the
    /// tasks whose dependencies that met become ready, the groups are announced, the deepest first, and the ready tasks that fit
    /// start.
    /// </summary>
    private void AfterTheSettlesAreWritten()
    {
        PublishHeld();
        foreach (var task in _settling)
        {
            _dependencies.Settled(task.Position, InstanceOf(task).Status, _becomingReady);
        }

        _settling.Clear();
        var settledGroups = _rollUp.TakeSettled();
        foreach (var group in settledGroups)
        {
            _dependencies.Settled(group.Position, _rollUp.StatusOf(group.Position), _becomingReady);
        }

        MakeReady();
        AnnounceSettledGroups(settledGroups);
        StartWhatFits();
    }

    /// <summary>Publishes one event for each group settled, in the order given, each with the group's status and counts.</summary>
    private void AnnounceSettledGroups(IReadOnlyList<BuiltGroup> settledGroups)
    {
        foreach (var group in settledGroups)
        {
            Publish(new GroupSettled(_now, group.Path, _rollUp.StatusOf(group.Position), _rollUp.CountsOf(group)));
        }
    }

    /// <summary>
    /// Tries the ready tasks in declaration order and starts each one whose slots it can take. The
    /// starts are recorded, not flushed, and published and their bodies started once that write lands. With nothing to start,
    /// the run ends if nothing is running and nothing is ready. After a failed write nothing starts: Dagline applies a stop in
    /// place of the starts, unless one has been applied, so that nothing starts that could not be recorded.
    /// </summary>
    private void StartWhatFits()
    {
        if (_writeFailure is not null && !HasStopped)
        {
            Stop(StopRequester.Dagline, StopReason.JournalWriteFailed);
            return;
        }

        if (IsEndingEarly)
        {
            EndIfDone();
            return;
        }

        _held.BeginWalk();
        while (NextToTry() is var (position, wasHeld))
        {
            var task = _graph.TaskAt(position);
            var answer = _slots.Take(task);
            if (answer is SlotsAnswer.MaxRunningTasksReached)
            {
                break;
            }

            if (!wasHeld)
            {
                _ready.Remove(position);
            }

            if (answer is SlotsAnswer.Took)
            {
                if (wasHeld)
                {
                    _held.StartedFirst();
                }

                // Moved at once, not after the walk, so the snapshot with each start counts only the slots taken so far.
                var change = InstanceOf(task).Start(_now);
                _running.Add(position);
                Apply(task, change);
                Hold(change.Event!);
                _starting.Add(task);
            }
            else
            {
                _held.Hold(task, _slots.FullLimitOf(task));
            }
        }

        _held.EndWalk();
        if (_starting.Count == 0)
        {
            EndIfDone();
            return;
        }

        _entries.Clear();
        if (_onAJournal)
        {
            foreach (var task in _starting)
            {
                _entries.Add(new TaskStartedEntry(task.Path.ToString(), _now));
            }
        }

        Record(_entries, JournalFlush.None, AfterWrite.Starts);
    }

    /// <summary>The starts are written: they are published, then their bodies start, in declaration order.</summary>
    private void AfterTheStartsAreWritten()
    {
        PublishHeld();
        foreach (var task in _starting)
        {
            _effects.Add(Effect.StartBody(task));
        }

        _starting.Clear();
    }

    /// <summary>
    /// The write of the starts failed, so none starts: each task gives back its slots and stays ready, and its start is never
    /// published. The changes its start closed are taken all the same, unpublished, so that the changes after them are taken in
    /// the order they were made.
    /// </summary>
    private void StartsNotRecorded()
    {
        foreach (var held in _heldEvents)
        {
            _ = _snapshots.Take(held.Change);
        }

        _heldEvents.Clear();
        foreach (var task in _starting)
        {
            GiveBackTheSlotsOf(task);
            _running.Remove(task.Position);
            Apply(task, InstanceOf(task).StayReady(_now));
            _ready.Add(task.Position);
        }

        _starting.Clear();
    }

    /// <summary>
    /// The position of the task to try next, the first among the ready tasks and the held tasks that fit, and whether it is held;
    /// <see langword="null"/> once there is none.
    /// </summary>
    private (int Position, bool WasHeld)? NextToTry()
    {
        var held = _held.First();
        if (_ready.Count > 0 && (held is not { } first || _ready.Min < first))
        {
            return (_ready.Min, false);
        }

        return held is { } position ? (position, true) : null;
    }

    /// <summary>
    /// Makes ready, in declaration order, each task whose dependencies have all just been met and that is still pending: one a
    /// failure has blocked stays blocked.
    /// </summary>
    private void MakeReady()
    {
        _becomingReady.Sort(BuiltTask.ByPosition);
        foreach (var task in _becomingReady)
        {
            if (InstanceOf(task).Status is not NodeStatus.Pending)
            {
                continue;
            }

            var change = InstanceOf(task).MakeReady(_now);
            Apply(task, change);
            Publish(change.Event!);
            _ready.Add(task.Position);
        }

        _becomingReady.Clear();
    }

    /// <summary>The status of the node at <paramref name="position"/>: a task's is its instance's, and a group's is the roll-up's.</summary>
    private NodeStatus StatusAt(int position)
        => _instances[position] is { } instance ? instance.Status : _rollUp.StatusOf(position);

    /// <summary>
    /// The run ends when no task is running and, unless a drain or a stop has been applied, none is ready: its end is recorded,
    /// flushed, then the journal is closed and the end is published. Its outcome is complete when every task succeeded, and
    /// otherwise stopped after a drain or a stop, and incomplete without one. After a failed write it ends unrecorded instead,
    /// which takes precedence over each of them, and it records no end.
    /// </summary>
    private void EndIfDone()
    {
        if (HasEnded || !NothingIsRunning || (!IsEndingEarly && _rollUp.InRun(NodeStatus.Ready) > 0))
        {
            return;
        }

        var outcome = _rollUp.InRun(NodeStatus.Succeeded) == _graph.Tasks.Length ? RunOutcome.Complete
            : IsEndingEarly ? RunOutcome.Stopped
            : RunOutcome.Incomplete;
        _milestones = _milestones with { Ended = _now, Outcome = _writeFailure is null ? outcome : RunOutcome.Unrecorded };
        Record([new RunEndedEntry(_now, outcome)], JournalFlush.ToDisk, AfterWrite.End);
    }

    /// <summary>
    /// The end is written, or is not written since a write failed: the journal is closed, then the end is published. The end and
    /// the run's result carry the failure of a write either way, that of its end entry alone included, which leaves the run the
    /// outcome it reached.
    /// </summary>
    private void AfterTheEndIsWritten()
    {
        if (_onAJournal)
        {
            _effects.Add(Effect.CloseJournal);
        }

        Publish(new RunEnded(_now, _milestones.Outcome!.Value, _writeFailure));
        _effects.Add(Effect.EndRun(_writeFailure));
    }

    /// <summary>
    /// A task saves its checkpoint, or clears it. A task that is not running, since it has settled or the run has let go of it, is
    /// refused. After a failed write any save is refused with that failure, and nothing is written. A clearing of no checkpoint is
    /// made at once and writes nothing. Any other save is recorded, flushed, as the run's durability says, and made once that write
    /// lands, when the task's checkpoint changes; with no journal, at once. A save is in no event and no snapshot.
    /// </summary>
    private void SaveCheckpoint(BuiltTask task, CheckpointSave save)
    {
        var instance = InstanceOf(task);
        if (instance.CheckpointChangeRefusal() is { } refusal)
        {
            _effects.Add(Effect.SaveRefused(save, refusal));
            return;
        }

        if (_writeFailure is { } failed)
        {
            _effects.Add(Effect.SaveRefused(save, new JournalWriteException(failed)));
            return;
        }

        if (!Checkpoints.IsChangedBy(task, save.Text))
        {
            _effects.Add(Effect.SaveMade(save));
            return;
        }

        _saving = (task, save);
        Record([EntryOf(task, save.Text)], JournalFlush.ToDisk, AfterWrite.Save);
    }

    private JournalEntry EntryOf(BuiltTask task, string checkpoint)
        => checkpoint.Length == 0
            ? new CheckpointClearedEntry(task.Path.ToString(), _now)
            : new CheckpointSavedEntry(task.Path.ToString(), _now, checkpoint);

    private void AfterTheSaveIsWritten()
    {
        var (task, save) = _saving!.Value;
        _saving = null;
        Checkpoints.Saved(task, save.Text);
        _effects.Add(Effect.SaveMade(save));
    }

    /// <summary>
    /// The write of a save failed: the save is refused with the failure, so the task that made it learns its checkpoint was not
    /// kept.
    /// </summary>
    private void SaveNotRecorded(Exception failure)
    {
        var save = _saving!.Value.Save;
        _saving = null;
        _effects.Add(Effect.SaveRefused(save, new JournalWriteException(failure)));
    }

    /// <summary>
    /// The app asks the run to drain: unless a drain or a stop has been applied, nothing starts from now on, no task is told, and
    /// the run ends once nothing is running. A drain asked for again, or during a stop, changes nothing.
    /// </summary>
    private void Drain()
    {
        if (LifeNow is not Life.Running)
        {
            return;
        }

        ApplyDrain();
        EndIfDone();
    }

    private void ApplyDrain()
    {
        _milestones = _milestones with { Drain = new DrainState(_now) };
        Publish(new DrainRequested(_now));
    }

    /// <summary>
    /// A stop is asked for: unless one has been applied, nothing starts from now on, the tasks are signalled, and the run waits for
    /// those running for the grace period. A zero grace period lets go of them at once; with nothing running the run ends. A stop
    /// can follow a drain, and a stop asked for again changes nothing, whoever asks: only the grace period ends the wait.
    /// </summary>
    private void Stop(StopRequester by, StopReason reason)
    {
        if (LifeNow is not (Life.Running or Life.Draining))
        {
            return;
        }

        ApplyStop(by, reason);
        if (_gracePeriod == TimeSpan.Zero && !NothingIsRunning)
        {
            LetGo();
            return;
        }

        EndIfDone();
    }

    /// <summary>
    /// Applies a stop: the tasks are signalled and, when tasks are running and the grace period is limited and more than zero, its
    /// timer is started, both before the stop is published, so the token is signalled before the run can end and a reporter that
    /// hears of the stop finds the grace period already running.
    /// </summary>
    private void ApplyStop(StopRequester by, StopReason reason)
    {
        _milestones = _milestones with
        {
            Stop = new StopState(_now, _gracePeriod, GracePeriodRules.DeadlineFrom(_now, _gracePeriod), by, reason),
        };
        _effects.Add(Effect.SignalTheTasks);
        if (!NothingIsRunning && !GracePeriodRules.IsUnlimited(_gracePeriod) && _gracePeriod > TimeSpan.Zero)
        {
            _effects.Add(Effect.StartGracePeriod(_gracePeriod));
        }

        Publish(new StopRequested(_now, by, _gracePeriod));
    }

    /// <summary>
    /// The grace period is over, or was zero: unless nothing is running, the grace end is published at once, then each running
    /// task is let go of in declaration order, settled as let go. Those settles are recorded, flushed, before they are
    /// published, as any settle is, and what follows from them is decided once that write lands.
    /// </summary>
    private void LetGo()
    {
        if (NothingIsRunning)
        {
            return;
        }

        Publish(new GraceEnded(_now));
        _entries.Clear();
        foreach (var task in _graph.Tasks)
        {
            if (InstanceOf(task).Status is NodeStatus.Running)
            {
                FreezeSampleOf(task);
                Settle(task, InstanceOf(task).LetGo(_now), _entries);
            }
        }

        Record(_entries, JournalFlush.ToDisk, AfterWrite.Settles);
    }

    /// <summary>
    /// Asks for a write as the last effect of the list and keeps what follows it until its result is given; or, with no journal,
    /// nothing to write, or once a write has failed, goes straight on. The settles and the starts, made for every task, build no
    /// entries with no journal, and with one fill a list kept for them; the rest are few, and are built either way.
    /// </summary>
    private void Record(List<JournalEntry> entries, JournalFlush flush, AfterWrite follows)
    {
        if (_onAJournal && entries.Count > 0 && _writeFailure is null)
        {
            _effects.Add(Effect.Record(entries, flush));
            _afterWrite = follows;
            return;
        }

        Continue(follows);
    }

    /// <summary>The result of the write under way: what follows it is decided now.</summary>
    private void Written(in Input input)
    {
        if (input.Kind is not InputKind.Written)
        {
            throw new InvalidOperationException($"The step core awaits the result of a write, and was given the input {input.Kind}.");
        }

        var follows = _afterWrite;
        _afterWrite = AfterWrite.Nothing;
        if (input.Failure is not { } failure)
        {
            Continue(follows);
            return;
        }

        _writeFailure = failure;
        switch (follows)
        {
            case AfterWrite.Starts:
                StartsNotRecorded();
                break;
            case AfterWrite.Save:
                SaveNotRecorded(failure);
                break;
            case AfterWrite.RunStart or AfterWrite.Settles or AfterWrite.End:
                // The run's start and settles go on as though written, and stop in place of any start. The end keeps the outcome
                // the run reached, since the run had ended before its write failed.
                Continue(follows);
                return;
            default:
                throw new UnreachableException($"No write was under way, and its result was given: {follows}.");
        }

        // Which, once a write has failed, starts nothing: Dagline stops the run, unless a stop has been applied.
        StartWhatFits();
    }

    private void Continue(AfterWrite follows)
    {
        switch (follows)
        {
            case AfterWrite.RunStart:
                AfterTheRunStartIsWritten();
                break;
            case AfterWrite.Settles:
                AfterTheSettlesAreWritten();
                break;
            case AfterWrite.Starts:
                AfterTheStartsAreWritten();
                break;
            case AfterWrite.End:
                AfterTheEndIsWritten();
                break;
            case AfterWrite.Save:
                AfterTheSaveIsWritten();
                break;
            default:
                throw new UnreachableException($"No write was under way to continue from: {follows}.");
        }
    }

    /// <summary>
    /// Records a task as it is after a change to its instance, for the next snapshot, and tells the roll-up what the change means
    /// for the counts: its move of status or its wait's begin or end, if either, then the task's warning count, after every change.
    /// </summary>
    private void Apply(BuiltTask task, TaskChange change)
    {
        _snapshots.Record(task.Position, change.Task);

        switch (change.Event)
        {
            case TaskStatusChanged moved:
                _rollUp.TaskMoved(task, moved.From, moved.To);
                break;
            case WaitingChanged waited:
                _rollUp.TaskWaitChanged(task, waited.Waiting);
                break;
            case WarningAdded or null:
                break;
            default:
                throw new UnreachableException($"A change to a task produced an event no task change makes: {change.Event}.");
        }

        _rollUp.WarningCountIs(task, InstanceOf(task).WarningCount);
    }

    /// <summary>Publishes an event now, with what has changed in the snapshot since the last event.</summary>
    private void Publish(RunEvent runEvent) => _effects.Add(Effect.Publish(runEvent, ChangeSinceLastEvent()));

    /// <summary>Closes an event's change now, and holds its publish until the write under way has landed.</summary>
    private void Hold(RunEvent runEvent) => _heldEvents.Add(Effect.Publish(runEvent, ChangeSinceLastEvent()));

    private void PublishHeld()
    {
        _effects.AddRange(_heldEvents);
        _heldEvents.Clear();
    }

    /// <summary>What has changed in the snapshot since the last event, which from now on is part of the snapshot built next.</summary>
    private SnapshotChange ChangeSinceLastEvent()
    {
        TakeCountsBeyondKept();
        _rollUp.HandOverChanged(_snapshots);
        return _snapshots.Close(_milestones, _rollUp.RunCounts, _slots.Tally());
    }

    // Indexed by position among the nodes, so a group's place is empty.
    private TaskInstance InstanceOf(BuiltTask task) => _instances[task.Position]!;
}
