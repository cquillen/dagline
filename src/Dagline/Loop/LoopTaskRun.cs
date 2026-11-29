namespace Dagline;

/// <summary>
/// The run as a task's context sees it: everything a <see cref="TaskContext"/> asks of the run that started its task. Each call
/// names the task it is for, so one run serves every context it creates, and the context checks its arguments before it calls.
/// What a task reports reaches the run either as an input posted to the inbox, applied in the order the task made its calls, or as
/// a sample the task overwrites in a place of its own (ADR 0015).
/// </summary>
/// <remarks>
/// A post returns at once, so what a task reports as an input shows in the run's current snapshot once the loop has applied it,
/// not when the call returns. A checkpoint save is an input too, answered once the loop has applied it, and the checkpoint reads back
/// from the step core's cell, which the core writes as the save is made, before the loop answers it.
/// </remarks>
/// <param name="inbox">The run's inbox, to which the inputs are posted.</param>
/// <param name="samples">The tasks' samples, which the reports that are samples overwrite.</param>
/// <param name="graph">The graph the run runs.</param>
/// <param name="source">The run's current snapshot, from which a dependency's status is read.</param>
/// <param name="checkpoints">The step core's checkpoints of the tasks, as of the last save made.</param>
internal sealed class LoopTaskRun(Inbox inbox, TaskSamples samples, Graph graph, CurrentSnapshot source, TaskCheckpoints checkpoints)
{
    /// <summary>Overwrites the status text on the task's sample: progress is never posted.</summary>
    public void SetStatusText(BuiltTask task, string? text) => samples[task].SetStatusText(text);

    /// <summary>Overwrites the count on the task's sample: progress is never posted.</summary>
    public void SetCount(BuiltTask task, long current, long? total) => samples[task].SetCount(current, total);

    /// <summary>
    /// Posts a warning that is kept; one beyond the kept is only counted on the task's sample, and the first counted since the loop
    /// last took the counts posts that they changed.
    /// </summary>
    public void Warn(BuiltTask task, string warning)
    {
        if (samples[task].KeepWarning(out var countsChanged))
        {
            inbox.Post(Input.WarningKept(task, warning));
        }

        PostIfChanged(task, countsChanged);
    }

    /// <summary>Posts the message of a task's outcome.</summary>
    public void SetMessage(BuiltTask task, string message) => inbox.Post(Input.MessageSet(task, message));

    /// <summary>
    /// Posts the detail lines that are kept; those beyond the kept are only counted on the task's sample, and the first counted
    /// since the loop last took the counts posts, after the kept, that they changed.
    /// </summary>
    public void AddDetail(BuiltTask task, IEnumerable<string> texts)
    {
        var kept = LinesToPost(task, texts, out var countsChanged);
        if (kept.Length > 0)
        {
            inbox.Post(Input.DetailKept(task, kept));
        }

        PostIfChanged(task, countsChanged);
    }

    /// <summary>
    /// Posts a reported failure, with the detail lines of it that are kept: from then on the task settles failed as a reported
    /// failure, however its body ends. The task's detail lines and its failure's share one limit, counted on its sample.
    /// </summary>
    public void Fail(BuiltTask task, string message, IEnumerable<string> detail)
    {
        inbox.Post(Input.FailureReported(task, message, LinesToPost(task, detail, out var countsChanged)));
        PostIfChanged(task, countsChanged);
    }

    /// <summary>
    /// Posts the opening of a waiting scope, always: only the core knows whether the task is still running, and it ignores the
    /// scope, and its close, for a task that is not.
    /// </summary>
    public void OpenWaitingScope(BuiltTask task, string? text) => inbox.Post(Input.WaitOpened(task, text));

    /// <summary>Posts the closing of one waiting scope of a task.</summary>
    public void CloseWaitingScope(BuiltTask task) => inbox.Post(Input.WaitClosed(task));

    /// <summary>The task's checkpoint as of the last save the loop answered: a save reads back once it has completed.</summary>
    public string CheckpointOf(BuiltTask task) => checkpoints[task];

    /// <summary>
    /// Saves a task's checkpoint, or clears it when <paramref name="text"/> is empty.
    /// Posts the save and returns at once, blocking no thread: the task completes once the loop has made the save, its entry written
    /// when the run is on a journal, or faults with what refused it. Once the run has ended, it is refused on this thread.
    /// </summary>
    public Task SaveCheckpointAsync(BuiltTask task, string text) => inbox.PostSave(task, text);

    /// <summary>
    /// The status of a node the task depends on, as of the last snapshot the loop published: the status of a dependency changes only
    /// with an event, so this is the status a reporter holding that event reads. It answers whether or not the task has settled.
    /// </summary>
    /// <exception cref="ArgumentException">The task does not depend on the node.</exception>
    public NodeStatus StatusOf(BuiltTask task, Node dependency)
        => source.Published.Nodes[graph.DependencyPositionOf(task, dependency)].Status;

    /// <summary>The lines of <paramref name="texts"/>, one for each line break, as far as the task's sample keeps them.</summary>
    private string[] LinesToPost(BuiltTask task, IEnumerable<string> texts, out bool countsChanged)
    {
        string[] lines = [.. texts.SelectMany(LineBreaks.Lines)];
        var kept = samples[task].KeepDetail(lines.Length, out countsChanged);
        return kept == lines.Length ? lines : lines[..kept];
    }

    /// <summary>Posts that the task's counts beyond the kept changed, when its sample asked for it.</summary>
    private void PostIfChanged(BuiltTask task, bool countsChanged)
    {
        if (countsChanged)
        {
            inbox.Post(Input.CountsBeyondKeptChanged(task));
        }
    }
}
