namespace Dagline;

/// <summary>
/// One waiting scope of a task, which closes when disposed. Disposing it again does nothing. The run is told of every close, and
/// ignores one for a task that is not running, as it ignored the opening.
/// </summary>
internal sealed class WaitingScope : IDisposable
{
    private readonly LoopTaskRun _run;
    private readonly BuiltTask _task;
    private int _closed;

    public WaitingScope(LoopTaskRun run, BuiltTask task)
    {
        _run = run;
        _task = task;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _closed, 1) == 0)
        {
            _run.CloseWaitingScope(_task);
        }
    }
}
