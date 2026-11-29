namespace Dagline;

/// <summary>
/// The slots of one run: how many are in use of the max running tasks and of each limit the graph names,
/// kept up to date as tasks start and settle. The max running tasks behaves as a limit that every task holds.
/// </summary>
/// <remarks>
/// It is not safe to use from several threads at once: <see cref="StepCore"/> owns it and changes it one input at a time.
/// </remarks>
/// <param name="sizes">The max running tasks and the size of each limit the graph names.</param>
internal sealed class Slots(LimitSizes sizes)
{
    private readonly int[] _inUse = new int[sizes.Limits.Length];
    private int _running;
    private int[]? _tally;
    private int _tallyVersion;

    /// <summary>
    /// A number that changes each time a slot is taken or given back, so that a tally of the slots in use can be kept while it
    /// stays the same.
    /// </summary>
    public int Version { get; private set; }

    /// <summary>
    /// How many times <see cref="Take"/> has been called, whatever it answered: the work of starting tasks, which a test reads to
    /// check that a run's tries grow with its number of tasks and not with their square.
    /// </summary>
    public int Tries { get; private set; }

    private bool IsAtMaxRunningTasks => LimitUse.AreAllHeld(sizes.MaxRunningTasks, _running);

    /// <summary>
    /// The slots in use now, as a tally <see cref="LimitUses"/> reads: the max running tasks', then each limit's, in the order the
    /// graph first names them. Until a slot is next taken or given back, every call gives the same array, so the snapshots of
    /// events that take or give back no slot share one. A change of slots gives a new array: nothing ever changes one handed out.
    /// </summary>
    public int[] Tally()
    {
        if (_tally is null || _tallyVersion != Version)
        {
            var tally = new int[1 + _inUse.Length];
            tally[0] = _running;
            _inUse.CopyTo(tally, 1);
            _tally = tally;
            _tallyVersion = Version;
        }

        return _tally;
    }

    /// <summary>
    /// Takes one slot of the max running tasks and of every limit a task holds, if each has one free.
    /// A task that does not fit takes none, so it never holds one slot while it waits for another.
    /// The max running tasks is looked at first, since every task holds a slot of it.
    /// </summary>
    public SlotsAnswer Take(BuiltTask task)
    {
        Tries++;
        if (IsAtMaxRunningTasks)
        {
            return SlotsAnswer.MaxRunningTasksReached;
        }

        if (FullLimitAmong(task.HeldLimits.AsSpan()) is not null)
        {
            return SlotsAnswer.LimitFull;
        }

        _running++;
        foreach (var limit in task.HeldLimits)
        {
            _inUse[limit]++;
        }

        Version++;

        return SlotsAnswer.Took;
    }

    /// <summary>
    /// The first of <paramref name="limits"/> that is full, each given as its position among <see cref="Graph.LimitNames"/>,
    /// or <see langword="null"/> when every one has room.
    /// </summary>
    // A loop, not LINQ: the ready tasks are tried after every settle, and a lambda over the slots would be allocated on each try.
    public int? FullLimitAmong(ReadOnlySpan<int> limits)
    {
        foreach (var limit in limits)
        {
            if (LimitUse.AreAllHeld(sizes.Limits[limit], _inUse[limit]))
            {
                return limit;
            }
        }

        return null;
    }

    /// <summary>The first limit the task holds that is full, which <see cref="Take"/> answered <see cref="SlotsAnswer.LimitFull"/> for.</summary>
    /// <exception cref="InvalidOperationException">None of the limits the task holds is full.</exception>
    public int FullLimitOf(BuiltTask task)
        => FullLimitAmong(task.HeldLimits.AsSpan())
            ?? throw new InvalidOperationException($"No limit the task '{task.Path}' holds is full.");

    /// <summary>Gives back the slots a task took when it started.</summary>
    public void GiveBack(BuiltTask task)
    {
        _running--;
        foreach (var limit in task.HeldLimits)
        {
            _inUse[limit]--;
        }

        Version++;
    }
}
