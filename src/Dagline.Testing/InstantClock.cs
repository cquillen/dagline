namespace Dagline.Testing;

/// <summary>
/// A clock on which every finite delay and timer ends at once, and whose time jumps on to when the delay is due as it does. Pass it as
/// <see cref="RunOptions.TimeProvider"/>, and a graph whose tasks wait for hours completes in milliseconds. A delay or timer
/// with an infinite due time never ends.
/// </summary>
/// <remarks>
/// <para>
/// The clock starts at midnight UTC on 1 January 2000, the same instant for every clock made, so a test sees the same times on
/// every run. Its <see cref="LocalTimeZone"/> is UTC. Time only moves forward, and only when a timer made from the clock fires.
/// A timer's due time is fixed when it is made or changed: the clock's time at that moment plus its due time. The timer fires as
/// soon as the thread pool runs it, first moving the clock to its due time if that is later than now, and leaving the clock where
/// it is otherwise, so time never moves backwards. Two delays made before either fires end at the later of the two, not at their
/// sum, as on the clock of a <see cref="ScriptedRun"/>. Delays made one after another, each once the last has ended, add up. A
/// timer fires as soon as the thread pool runs it, so a delay made after another has fired starts from the time that one moved
/// the clock to: after several concurrent delays the time is somewhere between the latest of them and their sum, depending on the
/// order they were made and fired in. Nothing a caller can do holds a firing back, so no caller can make sure that concurrent
/// delays are all made before any fires and so end at the latest of them: all that is certain is that the time ends within those
/// bounds and never moves backwards. A test that needs exact times, concurrent delays among them, uses a scripted run's clock, or
/// a <see cref="TaskHarness"/> with no clock passed, whose own clock moves only when the harness fires a timer.
/// <see cref="GetTimestamp"/> counts the same time as <see cref="GetUtcNow"/>, so elapsed time measured either way is the same.
/// </para>
/// <para>
/// A callback never runs inside the call that created or changed its timer: it is queued to the thread pool. A periodic timer
/// fires again and again, each firing due one period after the last was due, until it is disposed or changed. The guard does not
/// stop it: the guard is checked only when a delay or timer is made, so a periodic timer already made keeps firing past it. Do
/// not hand the clock to anything that keeps a periodic timer for the life of a run, such as a reporter: that timer would keep
/// firing and spin.
/// </para>
/// <para>
/// A run measures its <see cref="RunOptions.ReporterWait"/> on its clock, so on this clock a limited reporter wait runs out as soon
/// as the thread pool runs its timer, moving the time on to the end of the wait: whether a reporter is still busy by then, and so dropped,
/// is a race. Set the reporter wait to <see cref="Timeout.InfiniteTimeSpan"/> to let every reporter finish. A run with no busy
/// reporter at its end makes no timer for it, and once the guard is passed a run that does need one still returns its result, each
/// reporter dropped then carrying the <see cref="ClockGuardException"/>. The grace period after a stop is measured on the clock
/// too: a limited one runs out as soon as the thread pool runs its timer, and once the guard is passed a stop with tasks still
/// running ends the grace period at once, the run letting go of them, and still returns its result.
/// </para>
/// <para>
/// The clock is safe to use from several threads at once.
/// </para>
/// </remarks>
public sealed class InstantClock : TimeProvider
{
    /// <summary>The instant every clock of the package starts at: midnight UTC on 1 January 2000.</summary>
    internal static readonly DateTimeOffset Start = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>The guard of a clock made with none: 7 days.</summary>
    internal static readonly TimeSpan DefaultGuard = TimeSpan.FromDays(7);

    private static readonly TimeSpan _maxTime = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    private readonly TimeSpan _guard;
    private long _elapsedTicks;

    /// <summary>Creates a clock at its fixed starting instant.</summary>
    /// <param name="guard">
    /// The most fake time the clock may pass before it refuses to make another delay or timer. Once more than this has passed,
    /// <see cref="CreateTimer"/>, and so every <see cref="Task.Delay(TimeSpan, TimeProvider)"/> on the clock, throws
    /// <see cref="ClockGuardException"/>. Inside a task body that fails the task as an unexpected failure, so a check that never
    /// returns <see langword="true"/> ends the task instead of spinning for ever. The default is 7 days. Set it higher for a task
    /// that legitimately waits for longer. The guard is checked only when a delay or timer is made: a periodic timer already
    /// made keeps firing, and moving the time forward, past the guard until it is disposed or changed.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="guard"/> is zero or less.</exception>
    public InstantClock(TimeSpan? guard = null)
    {
        _guard = guard ?? DefaultGuard;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_guard, TimeSpan.Zero, nameof(guard));
    }

    /// <summary>The time zone the clock reports as local: always <see cref="TimeZoneInfo.Utc"/>.</summary>
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    /// <summary>The number of timestamp ticks in one second of the clock's time: <see cref="TimeSpan.TicksPerSecond"/>.</summary>
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    /// <summary>The clock's current time: its fixed starting instant plus all the time its timers have moved it forward.</summary>
    /// <returns>The current time, in UTC.</returns>
    public override DateTimeOffset GetUtcNow() => Start + Elapsed;

    /// <summary>
    /// A timestamp of the clock's current time, in ticks of <see cref="TimestampFrequency"/>. It counts the same time as
    /// <see cref="GetUtcNow"/>.
    /// </summary>
    /// <returns>The current timestamp.</returns>
    public override long GetTimestamp() => Interlocked.Read(ref _elapsedTicks);

    /// <summary>
    /// Creates a timer that fires as soon as the thread pool runs it once <paramref name="dueTime"/> is not infinite, first moving
    /// the clock's time on to its due time, the time now plus <paramref name="dueTime"/>, unless the clock is already past it.
    /// </summary>
    /// <param name="callback">Called each time the timer fires, never inside this call.</param>
    /// <param name="state">Passed to <paramref name="callback"/>.</param>
    /// <param name="dueTime">The fake time until the first firing. <see cref="Timeout.InfiniteTimeSpan"/> makes a timer that never fires until changed.</param>
    /// <param name="period">
    /// The fake time between later firings. <see cref="Timeout.InfiniteTimeSpan"/> or zero makes a timer that fires once.
    /// </param>
    /// <returns>
    /// The timer. Disposing it stops any firing not yet begun. Its <see cref="ITimer.Change"/> validates its arguments as this
    /// method does.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="callback"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="dueTime"/> or <paramref name="period"/> is negative other than <see cref="Timeout.InfiniteTimeSpan"/>, or
    /// more than <see cref="uint.MaxValue"/> - 1 milliseconds, the same range <see cref="TimeProvider.System"/> accepts. Time
    /// does not move.
    /// </exception>
    /// <exception cref="ClockGuardException">More fake time than the clock's guard has passed since the clock was made.</exception>
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ArgumentNullException.ThrowIfNull(callback);
        ThrowIfOutOfRange(dueTime, period);
        ThrowIfPastGuard();
        var timer = new InstantTimer(this, callback, state);
        timer.Change(dueTime, period);
        return timer;
    }

    /// <exception cref="ClockGuardException">More fake time than the clock's guard has passed since the clock was made.</exception>
    internal void ThrowIfPastGuard() => ThrowIfPast(Elapsed, _guard);

    /// <exception cref="ClockGuardException"><paramref name="elapsed"/> is more than <paramref name="guard"/>.</exception>
    internal static void ThrowIfPast(TimeSpan elapsed, TimeSpan guard)
    {
        if (elapsed > guard)
        {
            throw new ClockGuardException(elapsed, guard);
        }
    }

    /// <summary>
    /// Whether a timer with <paramref name="period"/> fires again after each firing: a period of zero or infinite makes a timer
    /// that fires once.
    /// </summary>
    internal static bool IsPeriodic(TimeSpan period) => period != Timeout.InfiniteTimeSpan && period != TimeSpan.Zero;

    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="dueTime"/> or <paramref name="period"/> is outside the range <see cref="TimeProvider.System"/> accepts.
    /// </exception>
    internal static void ThrowIfOutOfRange(TimeSpan dueTime, TimeSpan period)
    {
        ThrowIfOutOfRange(dueTime, nameof(dueTime));
        ThrowIfOutOfRange(period, nameof(period));
    }

    private static void ThrowIfOutOfRange(TimeSpan time, string name)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(time, Timeout.InfiniteTimeSpan, name);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(time, _maxTime, name);
    }

    private TimeSpan Elapsed => TimeSpan.FromTicks(Interlocked.Read(ref _elapsedTicks));

    private void MoveTo(TimeSpan due)
    {
        var now = Interlocked.Read(ref _elapsedTicks);
        while (due.Ticks > now)
        {
            var seen = Interlocked.CompareExchange(ref _elapsedTicks, due.Ticks, now);
            if (seen == now)
            {
                return;
            }

            now = seen;
        }
    }

    private sealed class InstantTimer(InstantClock clock, TimerCallback callback, object? state) : ITimer
    {
        private readonly Lock _gate = new();
        private long _schedule;
        private bool _disposed;

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            ThrowIfOutOfRange(dueTime, period);
            long schedule;
            lock (_gate)
            {
                if (_disposed)
                {
                    return false;
                }

                schedule = ++_schedule;
            }

            if (dueTime != Timeout.InfiniteTimeSpan)
            {
                Queue(schedule, clock.Elapsed + dueTime, period);
            }

            return true;
        }

        public void Dispose()
        {
            lock (_gate)
            {
                _disposed = true;
                _schedule++;
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }

        private void Queue(long schedule, TimeSpan due, TimeSpan period) =>
            ThreadPool.QueueUserWorkItem(_ => Fire(schedule, due, period));

        private void Fire(long schedule, TimeSpan due, TimeSpan period)
        {
            lock (_gate)
            {
                if (schedule != _schedule)
                {
                    return;
                }

                clock.MoveTo(due);
            }

            callback(state);
            if (IsPeriodic(period))
            {
                Queue(schedule, due + period, period);
            }
        }
    }
}
