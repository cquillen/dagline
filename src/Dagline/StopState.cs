namespace Dagline;

/// <summary>The facts of a stop that a run has applied, as <see cref="Snapshot.Stop"/> gives them.</summary>
public sealed record StopState
{
    internal StopState(DateTimeOffset requestedAt, TimeSpan gracePeriod, DateTimeOffset? deadline, StopRequester by, StopReason reason)
    {
        RequestedAt = requestedAt;
        GracePeriod = gracePeriod;
        Deadline = deadline;
        By = by;
        Reason = reason;
    }

    /// <summary>When the run applied the stop: the time of its <see cref="StopRequested"/> event.</summary>
    public DateTimeOffset RequestedAt { get; }

    /// <summary>
    /// How long the run waits for its running tasks to end. <see cref="Timeout.InfiniteTimeSpan"/> means the run waits until they have.
    /// </summary>
    public TimeSpan GracePeriod { get; }

    /// <summary>
    /// When the wait for the running tasks ends at the latest, or <see langword="null"/> when the grace period is unlimited.
    /// </summary>
    public DateTimeOffset? Deadline { get; }

    /// <summary>
    /// Who asked for the stop: the app, or Dagline itself. It is the same as <see cref="StopRequested.By"/>, and is set in the same
    /// step that applies the stop, so a reporter can read it from a snapshot before it has handled that event. Why the run was
    /// stopped is <see cref="Reason"/>: read that, not this, to say why.
    /// </summary>
    public StopRequester By { get; }

    /// <summary>
    /// Why the run was stopped: <see cref="StopReason.AppAsked"/> for a stop the app asked for, whether by <see cref="Run.Stop"/>
    /// or its token, before the start or after it, and <see cref="StopReason.JournalWriteFailed"/> for the stop Dagline applies
    /// after a write to the journal failed.
    /// </summary>
    /// <remarks>
    /// It is decided once, in the step that applies the stop, and never changes: a stop is applied at most once, and a journal
    /// write that fails after a stop the app asked for leaves the reason <see cref="StopReason.AppAsked"/>. It is set in the
    /// snapshot handed with <see cref="StopRequested"/> and every later one.
    /// </remarks>
    public StopReason Reason { get; }
}
