namespace Dagline;

/// <summary>The kinds of <see cref="Effect"/>: a closed set, each carried out by one case of the loop.</summary>
internal enum EffectKind
{
    /// <summary>
    /// Writes journal entries, flushed or not. Always the last effect of its list: the result of the write is the next input the
    /// loop gives the core, ahead of anything in the inbox.
    /// </summary>
    Record,

    /// <summary>Publishes an event, with the snapshot just after it, which the loop builds as it publishes.</summary>
    Publish,

    /// <summary>Starts a task's body. The entry for its start, if the run is on a journal, is already written.</summary>
    StartBody,

    /// <summary>Closes the journal and lets go of it, so that a later run can continue it. It comes before the run's end is published.</summary>
    CloseJournal,

    /// <summary>
    /// Signals the token every task sees, through the host, so that no callback a body registered on it runs on the loop. It comes
    /// before the stop is published, so that the tasks' token is signalled before the run's result is available.
    /// </summary>
    SignalTheTasks,

    /// <summary>
    /// Starts the timer of the run's grace period on the run's clock, for the length the effect carries, whose end reaches the loop as
    /// <see cref="InputKind.GracePeriodOver"/>. The core alone holds the grace period, and asks for this only when tasks are running
    /// and the grace period is limited and more than zero. It comes before the stop is published, so that a reporter that hears of
    /// the stop finds the grace period already running.
    /// </summary>
    StartGracePeriod,

    /// <summary>
    /// The run has ended, with the failure of a write if one failed: the loop waits for its reporters, then returns its result,
    /// whose outcome is the one on the snapshot of the run's end, published just before.
    /// </summary>
    EndRun,

    /// <summary>
    /// Something that is not an event has changed the run, such as a task's message, so the current snapshot is out of date. The
    /// loop rebuilds it when it next finds its inbox empty, so a task that reports in a tight loop costs one rebuild, not one each.
    /// </summary>
    MarkCurrentOutOfDate,

    /// <summary>
    /// Answers a task's checkpoint save: made, once its entry is written, when the run is on a journal, and then the task's checkpoint
    /// reads back the saved text before the answer resumes the task; or refused, with the refusal the effect carries.
    /// </summary>
    AnswerSave,
}

/// <summary>
/// One thing the loop is to carry out, as <see cref="StepCore"/> decided it. A struct in a list the core reuses, so that deciding
/// an input allocates no effect objects, and an event carries what it changed in the snapshot and never a snapshot: the loop
/// builds each snapshot as it publishes its event, never for every event of a step beforehand.
/// </summary>
/// <param name="Kind">What to carry out.</param>
/// <param name="Event">The event to publish, for <see cref="EffectKind.Publish"/>.</param>
/// <param name="Change">What the event changed in the run's snapshot, for <see cref="EffectKind.Publish"/>.</param>
/// <param name="Task">The task whose body to start, for <see cref="EffectKind.StartBody"/>, or whose save to answer.</param>
/// <param name="Entries">The entries to write, for <see cref="EffectKind.Record"/>.</param>
/// <param name="Flush">Whether the entries are flushed to the disk, for <see cref="EffectKind.Record"/>.</param>
/// <param name="Save">The save to answer, for <see cref="EffectKind.AnswerSave"/>.</param>
/// <param name="Refusal">What refuses the save, for <see cref="EffectKind.AnswerSave"/>: <see langword="null"/> when it is made.</param>
/// <param name="JournalError">
/// The file system's failure of a write: for <see cref="EffectKind.EndRun"/>, if one failed, and for
/// <see cref="EffectKind.AnswerSave"/>, the failure the save is refused with, which the loop wraps in a
/// <see cref="JournalWriteException"/> holding the current snapshot.
/// </param>
/// <param name="GracePeriod">How long the grace period's timer runs, for <see cref="EffectKind.StartGracePeriod"/>.</param>
internal readonly record struct Effect(
    EffectKind Kind,
    RunEvent? Event = null,
    SnapshotChange Change = default,
    BuiltTask? Task = null,
    IReadOnlyList<JournalEntry>? Entries = null,
    JournalFlush Flush = JournalFlush.None,
    CheckpointSave? Save = null,
    Exception? Refusal = null,
    Exception? JournalError = null,
    TimeSpan GracePeriod = default)
{
    public static Effect CloseJournal { get; } = new(EffectKind.CloseJournal);

    public static Effect MarkCurrentOutOfDate { get; } = new(EffectKind.MarkCurrentOutOfDate);
    public static Effect SignalTheTasks { get; } = new(EffectKind.SignalTheTasks);

    public static Effect StartGracePeriod(TimeSpan gracePeriod) => new(EffectKind.StartGracePeriod, GracePeriod: gracePeriod);

    public static Effect Record(IReadOnlyList<JournalEntry> entries, JournalFlush flush) => new(EffectKind.Record, Entries: entries, Flush: flush);

    public static Effect Publish(RunEvent runEvent, SnapshotChange change) => new(EffectKind.Publish, runEvent, change);

    public static Effect StartBody(BuiltTask task) => new(EffectKind.StartBody, Task: task);

    public static Effect EndRun(Exception? journalError) => new(EffectKind.EndRun, JournalError: journalError);

    public static Effect SaveMade(BuiltTask task, CheckpointSave save) => new(EffectKind.AnswerSave, Task: task, Save: save);

    public static Effect SaveRefused(BuiltTask task, CheckpointSave save, Exception refusal)
        => new(EffectKind.AnswerSave, Task: task, Save: save, Refusal: refusal);

    public static Effect SaveNotWritten(BuiltTask task, CheckpointSave save, Exception failure)
        => new(EffectKind.AnswerSave, Task: task, Save: save, JournalError: failure);
}
