namespace Dagline.TestSupport;

/// <summary>
/// A reporter that keeps every event it is handed, with the snapshot and the token handed with it, in the order received.
/// A test runs a graph with one of these and asserts on what it recorded once the run has ended.
/// <see cref="HeldAt"/> makes one that also holds a call open until the test releases it, so that a test can let a run move on while
/// this reporter falls behind, or is stuck, without sleeping.
/// </summary>
public sealed class RecordingReporter : IReporter
{
    private readonly Lock _gate = new();
    private readonly List<RunEvent> _events = [];
    private readonly List<Snapshot> _snapshots = [];
    private readonly List<CancellationToken> _tokens = [];
    private readonly TaskCompletionSource<ISnapshotSource> _source = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly string? _holdsAt;
    private readonly bool _honoursToken;

    // No RunContinuationsAsynchronously: the held call ends inline where the release, or the cancellation of its token, runs, and
    // the run's await of the call posts what follows back to the context it was delivered on: under a scripted run, the next pump.
    private readonly TaskCompletionSource _released = new();

    /// <summary>A reporter that records every event and holds no call.</summary>
    public RecordingReporter()
    {
    }

    private RecordingReporter(string holdsAt, bool honoursToken)
    {
        _holdsAt = holdsAt;
        _honoursToken = honoursToken;
    }

    /// <summary>
    /// Completes once the reporter has been handed <see cref="RunStarted"/>, with the snapshot source that event carries.
    /// A test reads <see cref="ISnapshotSource.Current"/> from it while task bodies are paused.
    /// </summary>
    public Task<ISnapshotSource> Source => _source.Task;

    /// <summary>The events received so far, in the order received, including one the reporter is holding.</summary>
    public IReadOnlyList<RunEvent> Events
    {
        get
        {
            lock (_gate)
            {
                return [.. _events];
            }
        }
    }

    /// <summary>The snapshot handed with each event: <c>Snapshots[i]</c> came with <c>Events[i]</c>.</summary>
    public IReadOnlyList<Snapshot> Snapshots
    {
        get
        {
            lock (_gate)
            {
                return [.. _snapshots];
            }
        }
    }

    /// <summary>
    /// The token handed with each event: <c>Tokens[i]</c> came with <c>Events[i]</c>. A test reads from it whether the run cancelled
    /// a call's token, as it does when it drops the reporter.
    /// </summary>
    public IReadOnlyList<CancellationToken> Tokens
    {
        get
        {
            lock (_gate)
            {
                return [.. _tokens];
            }
        }
    }

    /// <summary>Each event received so far as one line of text, as <see cref="EventLine.Describe"/> writes it.</summary>
    public IReadOnlyList<string> Lines => [.. Events.Select(EventLine.Describe)];

    /// <summary>
    /// A reporter that records every event, and holds open the call for the event whose line is <paramref name="line"/>, as
    /// <see cref="EventLine.Describe"/> writes it, until <see cref="Release"/> or <see cref="Throw"/>: <c>HeldAt("run started")</c>
    /// holds at the first event. The event is recorded before the call is held. Once released, every later call returns as soon as
    /// it has recorded its event.
    /// </summary>
    /// <remarks>
    /// The held call resumes with no hop through the thread pool. Under a scripted run it comes back to the pump that delivered to it,
    /// so a test releases it and pumps: <c>reporter.Release(); run.Pump();</c>.
    /// </remarks>
    /// <param name="line">The line of the event to hold at.</param>
    /// <param name="honoursToken">
    /// Whether the held call also ends, with an <see cref="OperationCanceledException"/>, once its token is cancelled. By default it
    /// ignores its token, as a stuck reporter would, and ends only when the test releases it.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="line"/> is <see langword="null"/>.</exception>
    public static RecordingReporter HeldAt(string line, bool honoursToken = false)
    {
        ArgumentNullException.ThrowIfNull(line);
        return new RecordingReporter(line, honoursToken);
    }

    /// <summary>Lets the held call return, or the call yet to be held return at once. A reporter that holds no call ignores it.</summary>
    public void Release() => _released.TrySetResult();

    /// <summary>
    /// Makes the held call, or the call yet to be held, end by throwing <paramref name="exception"/>, as a failing reporter would.
    /// A reporter that holds no call ignores it.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="exception"/> is <see langword="null"/>.</exception>
    public void Throw(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        _released.TrySetException(exception);
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentNullException"><paramref name="runEvent"/> or <paramref name="snapshot"/> is <see langword="null"/>.</exception>
    public ValueTask OnEventAsync(RunEvent runEvent, Snapshot snapshot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(runEvent);
        ArgumentNullException.ThrowIfNull(snapshot);

        lock (_gate)
        {
            _events.Add(runEvent);
            _snapshots.Add(snapshot);
            _tokens.Add(cancellationToken);
        }

        if (runEvent is RunStarted started)
        {
            _source.TrySetResult(started.Source);
        }

        if (_holdsAt is null || EventLine.Describe(runEvent) != _holdsAt)
        {
            return ValueTask.CompletedTask;
        }

        return new ValueTask(_honoursToken ? _released.Task.WaitAsync(cancellationToken) : _released.Task);
    }
}
