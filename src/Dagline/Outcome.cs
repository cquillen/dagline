namespace Dagline;

/// <summary>
/// A task's outcome apart from its status, which the task instance holds beside it: a running task has a message, detail lines and
/// warnings before it has a settled status. <see cref="TaskInstance"/> owns it, makes it once for each <see cref="NodeSnapshot"/> of
/// the task, and it goes whole from the snapshot to the <see cref="TaskSettledEntry"/> of its settle and back from that entry to an
/// earlier success.
/// </summary>
/// <param name="Message">The one-line message, or <see langword="null"/> for none.</param>
/// <param name="Detail">The detail lines kept, and how many more were only counted.</param>
/// <param name="Warnings">The warnings kept, and how many more were only counted.</param>
/// <param name="Failure">Why the task failed, for a failed task.</param>
/// <param name="BlockedBy">The path of the failed task that blocked it, for a blocked task.</param>
internal sealed record Outcome(
    string? Message,
    KeptLines Detail,
    KeptLines Warnings,
    FailureKind? Failure = null,
    NodePath? BlockedBy = null)
{
    /// <summary>No message, no detail lines, no warnings, no failure and nothing blocking: the outcome a task begins with, and a group's.</summary>
    public static Outcome None { get; } = new(Message: null, KeptLines.None, KeptLines.None);
}
