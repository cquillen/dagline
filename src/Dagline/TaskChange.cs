namespace Dagline;

/// <summary>
/// What one change made to a task instance: the task as it is just after the change, the event the change produced, and what the
/// change means for the counts the task is in, a move of its status or the begin or end of its wait.
/// </summary>
/// <remarks>
/// The move and the wait are read from the event, not stored beside it: a change is made for every report, and with them stored
/// the HeldByOneSmallLimit benchmark fell far more often into its slow mode, about a fifth slower with Gen2 collections, at the
/// same allocation.
/// </remarks>
/// <param name="Task">
/// The task as a snapshot shows it just after the change, when the change built it; <see langword="null"/> when the change's
/// snapshot is to be taken from the instance once the change is closed. A task may report progress millions of times, and only
/// the last report before a snapshot is taken is ever read, so a report builds no node of its own.
/// </param>
/// <param name="Event">
/// The event the change produced, or <see langword="null"/> when it produced none. A move back that is never published, as when a
/// task stays ready, still carries its event, which says what the counts do.
/// </param>
internal readonly record struct TaskChange(NodeSnapshot? Task, RunEvent? Event)
{
    /// <summary>The move of the task's status, or <see langword="null"/> when its status stayed.</summary>
    public StatusMove? Move => Event is TaskStatusChanged moved ? new StatusMove(moved.From, moved.To) : null;

    /// <summary>
    /// <see langword="true"/> when the task's wait began, <see langword="false"/> when it ended, and <see langword="null"/> when neither.
    /// </summary>
    public bool? WaitBegan => Event is WaitingChanged waited ? waited.Waiting : null;
}
