namespace Dagline.Testing;

/// <summary>
/// A limit of real time, started when it is made: how long a scripted run's pump may wait for work it cannot see, such as a body's
/// real I/O. It is the one reader of the real clock in this package, as <c>CODING_STANDARDS.md</c> records under "Time is
/// injected": the limit fails a stuck test, so it cannot be on the run's clock, which only the test moves.
/// </summary>
internal readonly struct RealTimeLimit
{
    private readonly long _started;
    private readonly TimeSpan _limit;

    private RealTimeLimit(TimeSpan limit)
    {
        _started = TimeProvider.System.GetTimestamp();
        _limit = limit;
    }

    /// <summary>Starts a limit of <paramref name="limit"/> from now, or no limit for <see cref="Timeout.InfiniteTimeSpan"/>.</summary>
    public static RealTimeLimit StartingNow(TimeSpan limit) => new(limit);

    /// <summary>The time left of the limit: <see cref="Timeout.InfiniteTimeSpan"/> for no limit, and never less than zero.</summary>
    public TimeSpan Left
    {
        get
        {
            if (_limit == Timeout.InfiniteTimeSpan)
            {
                return _limit;
            }

            var left = _limit - TimeProvider.System.GetElapsedTime(_started);
            return left > TimeSpan.Zero ? left : TimeSpan.Zero;
        }
    }

    /// <summary>Completes with whether <paramref name="task"/> completed before the time left of the limit ran out.</summary>
    public async Task<bool> CompletesInTimeAsync(Task task)
    {
        var left = Left;
        if (left == Timeout.InfiniteTimeSpan)
        {
            await task.ConfigureAwait(false);
            return true;
        }

        if (left == TimeSpan.Zero)
        {
            return task.IsCompleted;
        }

        try
        {
            await task.WaitAsync(left, TimeProvider.System).ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }
}
