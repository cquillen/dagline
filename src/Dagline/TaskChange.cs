namespace Dagline;

/// <summary>
/// What one change made to a task instance: the task as it is just after the change, and the event the change produced.
/// </summary>
/// <remarks>
/// What the change means for the counts the task is in, a move of its status or the begin or end of its wait, is read from the
/// event, not stored beside it: a change is made for every report, and with them stored the HeldByOneSmallLimit benchmark fell
/// far more often into its slow mode, about a fifth slower with Gen2 collections, at the same allocation.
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
internal readonly record struct TaskChange(NodeSnapshot? Task, RunEvent? Event);
