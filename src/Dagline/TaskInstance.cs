namespace Dagline;

/// <summary>
/// One task during one run: its status, everything attached to it, whether it has reported a failure, and how many
/// waiting scopes it has open. It changes only through the operations below, each of which says what it produced.
/// </summary>
/// <remarks>
/// <para>
/// A status only moves forward, as <see cref="NodeStatusRules.CanMoveTo"/> allows. A change it does not allow throws
/// <see cref="InvalidOperationException"/>, since only a fault in Dagline can ask for one.
/// </para>
/// <para>
/// A report, an opened waiting scope and a closed waiting scope apply only while the task is running. On a task that is not running,
/// such as one the run has let go of, each is ignored and gives <see langword="null"/>. A change of checkpoint on such a task is refused
/// by the run, as <see cref="CheckpointChangeRefusal"/> answers.
/// </para>
/// <para>
/// It holds the task's data itself, and makes a <see cref="NodeSnapshot"/> of it for each change without keeping one.
/// An instance lives as long as its run, and one that held on to its latest snapshot would point from a long-lived object
/// at a new one with every change, which makes the garbage collector collect an older generation far more often.
/// </para>
/// <para>It is not thread-safe: only the run's loop calls it, one input at a time (ADR 0015).</para>
/// </remarks>
/// <param name="task">The task this is an instance of.</param>
/// <param name="checkpoint">The checkpoint the journal hands back to the task, or empty for none.</param>
internal sealed class TaskInstance(BuiltTask task, string checkpoint = "")
{
    private bool _failureReported;
    private int _openWaitingScopes;

    // The outcome's parts, held as fields and made into one Outcome only for a snapshot: an instance lives as long as its run, and
    // one that held an Outcome replaced with each report would point from a long-lived object at a new one each time.
    private string? _message;
    private KeptLines _detail = KeptLines.None;
    private KeptLines _warnings = KeptLines.None;
    private FailureKind? _failure;
    private NodePath? _blockedBy;
    private int _warningsBeyondKeptTaken;
    private int _detailBeyondKeptTaken;
    private string? _statusText;
    private long? _count;
    private long? _total;
    private DateTimeOffset? _waitingSince;
    private string? _waitingText;
    private DateTimeOffset? _started;
    private DateTimeOffset? _settled;
    private bool _isEarlierSuccess;

    public NodeStatus Status { get; private set; } = NodeStatus.Pending;

    /// <summary>
    /// The task's checkpoint: what the journal handed back, or what the task last saved in this run. Empty when there is none.
    /// It is never part of a snapshot.
    /// </summary>
    public string Checkpoint { get; private set; } = checkpoint;

    /// <summary>
    /// The instance of a task that begins the run as an earlier success: succeeded, with the outcome and settle time an earlier run
    /// recorded, and no start time. Its status never changes, so it makes no change and no event in this run.
    /// </summary>
    public static TaskInstance EarlierSuccess(BuiltTask task, TaskSettledEntry recorded)
    {
        var instance = new TaskInstance(task) { Status = NodeStatus.Succeeded, _isEarlierSuccess = true, _settled = recorded.Time };
        instance.Take(recorded.ToOutcome());

        return instance;
    }

    // Each report checks this itself: a helper that took the report as a lambda cost every report a closure.
    private bool IsRunning => Status is NodeStatus.Running;

    /// <summary>How many warnings the task has added: those kept and those only counted.</summary>
    public int WarningCount => _warnings.Count;

    /// <summary>The task as a snapshot shows it now. Each call makes a new one.</summary>
    public NodeSnapshot ToNodeSnapshot() => new(task, Status, TaskCounts.OfOneTask(Status, waiting: _waitingSince is not null, _isEarlierSuccess))
    {
        Outcome = CurrentOutcome(),
        StatusText = _statusText,
        Count = _count,
        Total = _total,
        WaitingSince = _waitingSince,
        WaitingText = _waitingText,
        Started = _started,
        Settled = _settled,
    };

    /// <summary>Moves the task from pending to ready: every dependency is met.</summary>
    public TaskChange MakeReady(DateTimeOffset now) => Moved(from: MoveTo(NodeStatus.Ready), now);

    /// <summary>Moves the task from ready to running, as of <paramref name="now"/>.</summary>
    public TaskChange Start(DateTimeOffset now)
    {
        var from = MoveTo(NodeStatus.Running);
        _started = now;

        return Moved(from, now);
    }

    /// <summary>
    /// Moves a task that has just started back to ready, with no start time, as though it had never started: the
    /// write that recorded its start failed before its body started. The one move back a status makes.
    /// </summary>
    /// <returns>
    /// The task as it is now, with a move from running to ready that the run never publishes, so that the counts it is in move back.
    /// </returns>
    public TaskChange StayReady(DateTimeOffset now)
    {
        if (Status is not NodeStatus.Running)
        {
            throw new InvalidOperationException($"The task '{task.Path}' cannot stay ready: it is {Status}, not running.");
        }

        Status = NodeStatus.Ready;
        _started = null;
        return Moved(NodeStatus.Running, now);
    }

    /// <summary>Settles a pending task as blocked by the failed task at <paramref name="cause"/>.</summary>
    public TaskChange Block(NodePath cause, DateTimeOffset now) => SettleWith(Settling.Blocked(cause), now);

    /// <summary>
    /// Settles a running task as its body ended, by the one rule <see cref="SettlingOf"/> holds: a reported failure wins, then a
    /// cancellation exception after a stop is cancelled, then an exception that escaped is an unexpected failure, and otherwise
    /// the task succeeded.
    /// </summary>
    /// <param name="ended">How the body ended.</param>
    /// <param name="afterAStop">
    /// Whether the run has been stopped. Only a stop tells the tasks, so only after one is a cancellation exception a cancellation:
    /// during a drain, or with no stop at all, it is an unexpected failure.
    /// </param>
    /// <param name="now">When the task settles.</param>
    /// <returns>
    /// The end of its wait, when it had a waiting scope open, then its change of status. Nothing at all when the task is not running,
    /// as when its body ends after the run has let go of it.
    /// </returns>
    public IReadOnlyList<TaskChange> Settle(BodyEnding ended, bool afterAStop, DateTimeOffset now)
        => SettleRunning(SettlingOf(ended, _failureReported, afterAStop), now);

    /// <summary>
    /// Settles a running task the run lets go of when the grace period ends after a stop: cancelled, with a message that says so in
    /// place of any it set, over any failure it reported.
    /// </summary>
    /// <returns>As <see cref="Settle"/> returns.</returns>
    public IReadOnlyList<TaskChange> LetGo(DateTimeOffset now) => SettleRunning(Settling.LetGo, now);

    /// <summary>
    /// How a task whose body ended settles: the one place that weighs a reported failure, a cancellation after a stop and an
    /// unexpected failure against each other.
    /// </summary>
    private static Settling SettlingOf(BodyEnding ended, bool failureReported, bool afterAStop)
    {
        if (failureReported)
        {
            return Settling.ReportedFailure;
        }

        if (afterAStop && ended.EndedByCancellation)
        {
            return Settling.Cancelled;
        }

        return ended == BodyEnding.Succeeded ? Settling.Succeeded : Settling.Unexpected(ended);
    }

    private IReadOnlyList<TaskChange> SettleRunning(Settling settling, DateTimeOffset now)
    {
        if (!IsRunning)
        {
            return [];
        }

        _failureReported = false;

        if (_openWaitingScopes == 0)
        {
            return [SettleWith(settling, now)];
        }

        _openWaitingScopes = 0;
        return [EndWaiting(now), SettleWith(settling, now)];
    }

    /// <summary>
    /// Takes a task's progress as its sample held it when frozen: progress is a sample and not a report
    /// the instance is given (ADR 0015). Progress is never an event.
    /// </summary>
    public void TakeProgress(in ProgressSample progress)
    {
        _statusText = progress.StatusText;
        _count = progress.Count;
        _total = progress.Total;
    }

    /// <summary>
    /// Takes the counts of warnings and detail lines beyond the kept from the task's sample: they are
    /// counted on the task's side (ADR 0015). A count is taken only once every kept line of its kind has been applied, so a node
    /// never shows lines omitted before it lists the kept ones. Each adds to what is omitted: an unexpected failure's lines are
    /// counted here too, as the task settles.
    /// </summary>
    /// <returns>Whether either count changed what the task holds.</returns>
    public bool TakeCountsBeyondKept(CountsBeyondKept counts)
    {
        // Not ||: both counts are taken, whether or not the first changed anything.
        return TakeCountBeyondKept(ref _warnings, counts.Warnings, ref _warningsBeyondKeptTaken)
            | TakeCountBeyondKept(ref _detail, counts.Detail, ref _detailBeyondKeptTaken);
    }

    /// <summary>
    /// Adds to the lines omitted what the sample counted beyond the kept since the last take, once every kept line is applied.
    /// </summary>
    /// <returns>Whether it changed what the task holds.</returns>
    private static bool TakeCountBeyondKept(ref KeptLines lines, int beyondKept, ref int taken)
    {
        if (!lines.IsFull || beyondKept == taken)
        {
            return false;
        }

        lines = lines.WithMoreOmitted(beyondKept - taken);
        taken = beyondKept;
        return true;
    }

    /// <summary>
    /// Adds a warning that is kept, as one line, and produces <see cref="WarningAdded"/>. Only a kept warning reaches the instance:
    /// the task's sample decides which are kept and counts the rest.
    /// </summary>
    public TaskChange? Warn(string warning, DateTimeOffset now)
    {
        if (!IsRunning)
        {
            return null;
        }

        var kept = LineBreaks.OneLine(warning);
        _warnings = _warnings.With([kept]);

        return new TaskChange(Task: null, new WarningAdded(now, task.Path, kept));
    }

    /// <summary>Sets the message, as one line, or clears it when the message is empty. It is never an event.</summary>
    public TaskChange? SetMessage(string message)
    {
        if (!IsRunning)
        {
            return null;
        }

        ReplaceMessage(message);

        return Changed();
    }

    /// <summary>Adds detail lines, already split, up to the number kept. It is never an event.</summary>
    public TaskChange? AddDetail(IReadOnlyList<string> lines)
    {
        if (!IsRunning)
        {
            return null;
        }

        _detail = _detail.With(lines);

        return Changed();
    }

    /// <summary>
    /// Records a reported failure: sets the message and adds the detail lines, and from now on the task settles failed
    /// as a reported failure, however its body ends. It is never an event.
    /// </summary>
    public TaskChange? Fail(string message, IReadOnlyList<string> detail)
    {
        if (!IsRunning)
        {
            return null;
        }

        ReplaceMessage(message);
        _detail = _detail.With(detail);
        _failureReported = true;

        return Changed();
    }

    /// <summary>
    /// Opens one waiting scope. The first open scope begins the wait, with its text as one line (none when empty) and <paramref name="now"/>,
    /// and produces <see cref="WaitingChanged"/>. A scope that overlaps one already open produces nothing.
    /// </summary>
    public TaskChange? OpenWaitingScope(string? text, DateTimeOffset now)
    {
        if (!IsRunning)
        {
            return null;
        }

        _openWaitingScopes++;
        if (_openWaitingScopes > 1)
        {
            return Changed();
        }

        _waitingSince = now;
        _waitingText = LineBreaks.OneLineOrNone(text);

        return new TaskChange(Task: null, new WaitingChanged(now, task.Path, waiting: true, _waitingText, since: now));
    }

    /// <summary>
    /// Closes one waiting scope. The last open scope ends the wait and produces <see cref="WaitingChanged"/>.
    /// Closing a scope that leaves another open produces nothing.
    /// </summary>
    public TaskChange? CloseWaitingScope(DateTimeOffset now)
    {
        if (!IsRunning || _openWaitingScopes == 0)
        {
            return null;
        }

        _openWaitingScopes--;

        return _openWaitingScopes > 0 ? Changed() : EndWaiting(now);
    }

    /// <summary>
    /// What refuses a change of the task's checkpoint now: <see langword="null"/> while it is running, and otherwise the exception
    /// to answer the change with, since the task has settled, or the run has let go of it.
    /// </summary>
    public InvalidOperationException? CheckpointChangeRefusal() => IsRunning
        ? null
        : CheckpointSave.RefusalOf(task, $"it is {NameText.Of(Status)}, so the run no longer keeps anything it does");

    /// <summary>
    /// Whether <paramref name="text"/> would change the task's checkpoint: <see langword="false"/> only for a clearing of a checkpoint
    /// it does not have.
    /// </summary>
    public bool IsCheckpointChangedBy(string text) => text.Length > 0 || Checkpoint.Length > 0;

    /// <summary>
    /// Replaces the task's checkpoint with <paramref name="text"/>, which clears it when empty. The run calls it only once the save is
    /// made: after it has checked the save against <see cref="CheckpointChangeRefusal"/> and <see cref="IsCheckpointChangedBy"/>,
    /// and its entry has been written.
    /// </summary>
    public void ChangeCheckpoint(string text) => Checkpoint = text;

    private TaskChange EndWaiting(DateTimeOffset now)
    {
        var since = _waitingSince!.Value;
        var text = _waitingText;
        _waitingSince = null;
        _waitingText = null;

        // Built now, not when the change is closed: settling ends the wait and then moves the task, both before either is applied.
        return new TaskChange(ToNodeSnapshot(), new WaitingChanged(now, task.Path, waiting: false, text, since));
    }

    /// <summary>The task as it is after a report that is never an event.</summary>
    private static TaskChange Changed() => new(Task: null, Event: null);

    /// <summary>
    /// Settles the task as <paramref name="settling"/> says. What it reported while it ran stays, except that a settling with a
    /// message of its own replaces the task's message and adds its detail lines.
    /// </summary>
    private TaskChange SettleWith(Settling settling, DateTimeOffset now)
    {
        var from = MoveTo(settling.Status);
        _settled = now;
        _failure = settling.Failure;
        _blockedBy = settling.BlockedBy;
        if (settling.ReplacingMessage is not null)
        {
            ReplaceMessage(settling.ReplacingMessage);
            _detail = _detail.With(settling.AddedDetail);
        }

        return Moved(from, now);
    }

    /// <summary>Moves the task to a status, if the status may move that way.</summary>
    /// <returns>The status it moved from.</returns>
    /// <exception cref="InvalidOperationException">The change would move the status backwards, or out of a settled status.</exception>
    private NodeStatus MoveTo(NodeStatus to)
    {
        var from = Status;
        if (!from.CanMoveTo(to))
        {
            throw new InvalidOperationException($"The task '{task.Path}' cannot move from {from} to {to}: a status only moves forward.");
        }

        Status = to;

        return from;
    }

    /// <summary>The task as it is after a change of status, with the event that says so.</summary>
    private TaskChange Moved(NodeStatus from, DateTimeOffset now)
    {
        var moved = ToNodeSnapshot();

        return new TaskChange(moved, new TaskStatusChanged(now, moved, from, Status));
    }

    private void ReplaceMessage(string message) => _message = LineBreaks.OneLineOrNone(message);

    /// <summary>
    /// The task's outcome now, as one value for a snapshot: <see cref="Dagline.Outcome.None"/>, shared, while the task has none, as a
    /// task that has not started has not.
    /// </summary>
    private Outcome CurrentOutcome()
        => _message is null && _detail.Count == 0 && _warnings.Count == 0 && _failure is null && _blockedBy is null
            ? Outcome.None
            : new(_message, _detail, _warnings, _failure, _blockedBy);

    /// <summary>Takes <paramref name="outcome"/> as the task's own, in place of whatever it held.</summary>
    private void Take(Outcome outcome)
    {
        _message = outcome.Message;
        _detail = outcome.Detail;
        _warnings = outcome.Warnings;
        _failure = outcome.Failure;
        _blockedBy = outcome.BlockedBy;
    }

    /// <summary>
    /// How a task settles: the status it settles with and what goes with that status. What the task reported about itself while it
    /// ran is already in its outcome, and stays.
    /// </summary>
    /// <param name="Status">The settled status.</param>
    /// <param name="Failure">Why it failed, for a failed task.</param>
    /// <param name="BlockedBy">The failed task that blocked it, for a blocked task.</param>
    /// <param name="ReplacingMessage">The message that replaces the task's own, or <see langword="null"/> to keep the task's.</param>
    /// <param name="AddedDetail">
    /// The detail lines added after the task's own when <paramref name="ReplacingMessage"/> replaces its message, each one line.
    /// </param>
    private readonly record struct Settling(
        NodeStatus Status,
        FailureKind? Failure,
        NodePath? BlockedBy,
        string? ReplacingMessage,
        IReadOnlyList<string> AddedDetail)
    {
        /// <summary>The body ended without a failure, and the task reported none.</summary>
        public static Settling Succeeded { get; } = new(NodeStatus.Succeeded, Failure: null, BlockedBy: null, ReplacingMessage: null, []);

        /// <summary>The task reported a failure: its message and detail lines are those it reported, however its body ended.</summary>
        public static Settling ReportedFailure { get; }
            = new(NodeStatus.Failed, FailureKind.Reported, BlockedBy: null, ReplacingMessage: null, []);

        /// <summary>The body ended with a cancellation exception after the run was stopped.</summary>
        public static Settling Cancelled { get; } = new(NodeStatus.Cancelled, Failure: null, BlockedBy: null, ReplacingMessage: null, []);

        /// <summary>
        /// The task was still running when the grace period ended after a stop, and the run let go of it: cancelled, with a message
        /// that says so in place of any message the task set.
        /// </summary>
        public static Settling LetGo { get; }
            = new(NodeStatus.Cancelled, Failure: null, BlockedBy: null, ReplacingMessage: "still running when the grace period ended", []);

        /// <summary>
        /// The task will not run because the task at <paramref name="cause"/> failed and this one requires it, directly, through a
        /// group or through a chain of blocked tasks.
        /// </summary>
        public static Settling Blocked(NodePath cause) => new(NodeStatus.Blocked, Failure: null, cause, ReplacingMessage: null, []);

        /// <summary>
        /// The body let an exception escape, and it counts as an unexpected failure: the exception's message and lines, as
        /// <paramref name="ended"/> read them, replace the task's message and follow its detail lines.
        /// </summary>
        public static Settling Unexpected(BodyEnding ended)
            => new(NodeStatus.Failed, FailureKind.Unexpected, BlockedBy: null, ended.ReplacingMessage, ended.AddedDetail);
    }
}
