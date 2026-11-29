namespace Dagline;

/// <summary>
/// The checkpoint of each task of one run, by the task's position among the graph's nodes: its one home, which the step core owns.
/// The core alone writes a task's, once the task's save is made and before the effect that answers it, so a save that has completed
/// reads back its text. Any thread may read it at any time: a task's context reads it back from the body's threads. It is never part
/// of a snapshot.
/// </summary>
internal sealed class TaskCheckpoints
{
    private readonly string?[] _texts;

    /// <param name="graph">The graph the run runs.</param>
    /// <param name="atTheStart">The checkpoint each task begins the run with: what a continued journal hands back, or empty.</param>
    public TaskCheckpoints(Graph graph, Func<BuiltTask, string> atTheStart)
    {
        _texts = new string?[graph.Nodes.Length];
        foreach (var task in graph.Tasks)
        {
            _texts[task.Position] = atTheStart(task);
        }
    }

    /// <summary>The checkpoint of <paramref name="task"/> as of the last save made: empty when there is none.</summary>
    public string this[BuiltTask task] => Volatile.Read(ref _texts[task.Position])!;

    /// <summary>
    /// Whether <paramref name="text"/> would change the checkpoint of <paramref name="task"/>: <see langword="false"/> only for a
    /// clearing of a checkpoint it does not have.
    /// </summary>
    public bool IsChangedBy(BuiltTask task, string text) => text.Length > 0 || this[task].Length > 0;

    /// <summary>
    /// The save of <paramref name="task"/> is made: from now on it reads back <paramref name="text"/>, which clears it when empty.
    /// For the step core alone, once the save's entry has been written.
    /// </summary>
    public void Saved(BuiltTask task, string text) => Volatile.Write(ref _texts[task.Position], text);
}
