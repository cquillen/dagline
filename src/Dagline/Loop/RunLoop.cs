using System.Diagnostics.CodeAnalysis;

namespace Dagline;

/// <summary>
/// The one loop that owns a run, from its start until its result is returned (ADR 0015). It is the only reader
/// of the run's inbox and the only code that touches the run's state: it takes one input at a time, asks the step core what it
/// means, and carries out the effects the core returns, in the order given, deciding nothing.
/// </summary>
/// <remarks>
/// <para>
/// The run's life is the loop's control flow: read, decide, carry out, repeat; then, once the core has ended the run, wait for
/// the reporters for at most the reporter wait, still reading the inbox, and return. The loop awaits only its inbox: the reporters
/// being done and the reporter wait running out each reach it as an input. It reads the run's clock once for each input it
/// takes from the inbox but the message, detail lines, a reported failure and a change of a task's counts beyond the kept, which
/// carry no time (see <see cref="Input.IsTimed"/>
/// and the amendment to ADR 0015), and the result of a write, the next input after a record, is given to
/// the core with no time, ahead of anything in the inbox.
/// </para>
/// <para>
/// Each turn of the loop is run by the host: the first when the run starts, and each after the loop finds its inbox empty, when an
/// input is posted. A fault inside the loop faults the run's result and closes the inbox, and does not stop the tasks or signal
/// their token (ADR 0015). Each thing the loop lets go of as it faults is let go of even if another throws, so the result is
/// always completed.
/// </para>
/// </remarks>
[SuppressMessage(
    "Reliability",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "The source of the tasks' token has no timer and no wait handle is ever taken from it, and a body the run has ended may still hold its token. The grace period's timer is disposed when the run ends, and the reporter wait's when the loop returns.")]
internal sealed class RunLoop
{
    private readonly IRunHost _host;
    private readonly TimeProvider _clock;
    private readonly JournalFile? _journal;
    private readonly StepCore _core;
    private readonly HostedDelivery _delivery;
    private readonly LoopTaskRun _taskRun;
    private readonly TaskCheckpoints _checkpoints;
    private readonly CancellationTokenSource _tasksTokenSource = new();
    private readonly TaskCompletionSource<RunResult> _result;
    private readonly TimeSpan _reporterWait;

    private Exception? _journalError;

    // The last save the loop took: the only one that can still be waiting for its answer, since the core answers a save in the
    // input that brings it or in the result of its write, which is the next input.
    private CheckpointSave? _lastSave;
    private bool _currentIsOutOfDate;
    private CancellationTokenRegistration _hearsTheStop;
    private ITimer? _gracePeriodTimer;
    private ITimer? _reporterWaitTimer;

    /// <param name="graph">The graph to run.</param>
    /// <param name="settings">The settings of the run.</param>
    /// <param name="reporters">The run's reporters.</param>
    /// <param name="journal">
    /// The journal the run is on, already held, opened and read, or <see langword="null"/> for none. The loop owns it from here, and
    /// closes it before the run's end is published.
    /// </param>
    /// <param name="host">What runs things for the loop.</param>
    public RunLoop(Graph graph, RunSettings settings, IReadOnlyList<IReporter> reporters, JournalFile? journal, IRunHost host)
    {
        _host = host;
        _clock = settings.TimeProvider;
        _reporterWait = settings.ReporterWait;
        _journal = journal;
        Inbox = new Inbox(host);
        _delivery = new HostedDelivery(reporters, host);
        _result = new TaskCompletionSource<RunResult>(host.CompletionOptions);
        var samples = new TaskSamples(graph);
        Source = new CurrentSnapshot(samples);
        _core = new StepCore(graph, settings, journal?.Fold, Source, samples);
        _checkpoints = new TaskCheckpoints(graph, _core.CheckpointOf);
        _taskRun = new LoopTaskRun(Inbox, samples, graph, Source, _checkpoints);

        // Before the loop's first turn, on the starting thread: nothing else can read or change the core yet.
        Source.Publish(_core.TakeSnapshot(), _core.Sampled);
    }

    /// <summary>The run's inbox: the only way into the run.</summary>
    public Inbox Inbox { get; }

    /// <summary>The run's current snapshot, which the loop writes and anyone may read.</summary>
    public CurrentSnapshot Source { get; }

    /// <summary>
    /// Completes with the run's result once the run has ended and every reporter has handled every event or been dropped, or faults
    /// with what faulted the loop.
    /// </summary>
    public Task<RunResult> Result => _result.Task;

    /// <summary>
    /// Posts the run's start and has the host run the loop's first turn. A token already cancelled goes with the start; a later
    /// cancellation of the token posts a stop by the app, and the token is let go of once the run ends.
    /// </summary>
    /// <param name="cancellationToken">The app's token, whose cancellation is a stop by the app.</param>
    public void Start(CancellationToken cancellationToken)
    {
        var stopped = cancellationToken.IsCancellationRequested;
        Inbox.Post(stopped ? Input.StartStopped : Input.Start);
        if (!stopped)
        {
            // Posting runs no engine code, so the callback is safe on whichever thread cancels the token. Registered before the
            // first turn, so the loop that lets go of it at the end finds it set.
            _hearsTheStop = cancellationToken.UnsafeRegister(static loop => ((RunLoop)loop!).Stop(StopRequester.App), this);
        }

        _host.RunLoop(() => _ = RunAsync());
    }

    /// <summary>Asks the run to drain. Asked again, during a stop, or once the run has ended, it changes nothing.</summary>
    public void Drain() => Inbox.Post(Input.Drain);

    /// <summary>Asks the run to stop. Asked again, or once the run has ended, it changes nothing.</summary>
    public void Stop(StopRequester by) => Inbox.Post(Input.Stop(by));

    private async Task RunAsync()
    {
        try
        {
            while (true)
            {
                Input input;
                while (!Inbox.TryTake(out input))
                {
                    RebuildTheCurrentIfOutOfDate();
                    await Inbox.WaitAsync();
                }

                // Kept as soon as it leaves the inbox, so that a fault from here on answers it.
                if (input.Kind is InputKind.CheckpointSave)
                {
                    _lastSave = input.Save;
                }

                var now = input.IsTimed ? _clock.GetUtcNow() : default;
                if (input.Kind is InputKind.ReportersDone)
                {
                    break;
                }

                if (input.Kind is InputKind.ReporterWaitOver)
                {
                    // Dropping the busy reporters finishes them, so the reporters being done is the input that follows.
                    _delivery.DropTheBusy(input.Failure);
                    continue;
                }

                // A write's result continues the step the write is part of, so it is applied before the inbox is read again.
                var written = CarryOut(_core.Apply(input, now));
                while (written is { } result)
                {
                    written = CarryOut(_core.Apply(result, default));
                }
            }

            Inbox.Close();
            LetGoOf(_reporterWaitTimer);
            var ended = Source.Current;
            _result.TrySetResult(new RunResult(ended.Outcome!.Value, ended, _delivery.Errors, _journalError));
        }
        catch (Exception fault)
        {
            // A fault in Dagline itself, or in app code that broke the run: the app awaiting the result is told, and so is a task
            // awaiting a save, rather than either being left waiting for ever. Closing the inbox refuses the saves still queued. The
            // tasks are not stopped, and their token is not signalled.
            _lastSave?.Refuse(fault);
            Inbox.Close();
            LetGoOfTheJournal();
            LetGoOfTheTokenAndTheTimer();
            LetGoOf(_reporterWaitTimer);
            _result.TrySetException(fault);
        }
    }

    /// <summary>Carries out the effects of one input, in order.</summary>
    /// <returns>The result of the write, when the last effect was a record: it is the next input.</returns>
    private Input? CarryOut(IReadOnlyList<Effect> effects)
    {
        Input? written = null;
        var lastPublish = LastPublishIn(effects);

        // Indexed, not enumerated, so that no enumerator is allocated for each input.
        for (var i = 0; i < effects.Count; i++)
        {
            var effect = effects[i];
            switch (effect.Kind)
            {
                case EffectKind.Record:
                    written = Write(effect.Entries!, effect.Flush);
                    break;
                case EffectKind.Publish:
                    var snapshot = _core.SnapshotAfter(effect.Change);
                    Publish(effect.Event!, snapshot, i == lastPublish ? _core.Sampled : null);
                    break;
                case EffectKind.StartBody:
                    StartBody(effect.Task!);
                    break;
                case EffectKind.CloseJournal:
                    _journal!.Dispose();
                    break;
                case EffectKind.SignalTheTasks:
                    _host.Signal(_tasksTokenSource);
                    break;
                case EffectKind.StartGracePeriod:
                    StartGracePeriod(effect.GracePeriod);
                    break;
                case EffectKind.EndRun:
                    End(effect.JournalError);
                    break;
                case EffectKind.MarkCurrentOutOfDate:
                    _currentIsOutOfDate = true;
                    break;
                case EffectKind.AnswerSave:
                    AnswerSave(effect.Task!, effect.Save!, effect.Refusal, effect.JournalError);
                    break;
            }
        }

        return written;
    }

    /// <summary>
    /// Answers a save: a made save's text is what the task's checkpoint reads back from before the answer resumes the task, and the
    /// answer resumes it as the host says, never inline on the loop in an app. A save the journal could not take is refused with a
    /// <see cref="JournalWriteException"/> holding the current snapshot, as of the events published before it.
    /// </summary>
    private void AnswerSave(BuiltTask task, CheckpointSave save, Exception? refusal, Exception? notWritten)
    {
        if (refusal is not null)
        {
            save.Refuse(refusal);
            return;
        }

        if (notWritten is not null)
        {
            save.Refuse(new JournalWriteException(notWritten, Source.Current));
            return;
        }

        _checkpoints.Saved(task, save.Text);
        save.Made();
    }

    private Input Write(IReadOnlyList<JournalEntry> entries, JournalFlush flush)
    {
        try
        {
            _journal!.Append(entries, flush);
            return Input.Written(null);
        }
        catch (Exception cause) when (FileSystemFailure.Is(cause))
        {
            return Input.Written(cause);
        }
    }

    // The positions of the running tasks change for a reader of the current snapshot only with the last publish of an input's
    // effects, rather than with each start and settle: the core rebuilds them each time they are asked for after a change.
    private static int LastPublishIn(IReadOnlyList<Effect> effects)
    {
        for (var i = effects.Count - 1; i >= 0; i--)
        {
            if (effects[i].Kind is EffectKind.Publish)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// Makes the snapshot just after an event the current one, then hands the event to the reporters, so a reporter never reads a
    /// current snapshot older than an event it holds. The positions of the tasks running in it go with the last publish of an
    /// input's effects, and are <see langword="null"/> for any other, which keeps those published last.
    /// </summary>
    private void Publish(RunEvent runEvent, Snapshot snapshot, int[]? sampled)
    {
        _currentIsOutOfDate = false;
        Source.Publish(snapshot, sampled);
        _delivery.Publish(runEvent, snapshot);
    }

    /// <summary>
    /// Makes the run as it is now the current snapshot, if something that is not an event has changed it since the last event.
    /// Called only once the inbox is empty, so a burst of such inputs costs one snapshot.
    /// </summary>
    private void RebuildTheCurrentIfOutOfDate()
    {
        if (_currentIsOutOfDate)
        {
            _currentIsOutOfDate = false;
            Source.Publish(_core.TakeSnapshot(), _core.Sampled);
        }
    }

    private void StartBody(BuiltTask task)
    {
        var context = new TaskContext(_taskRun, task, _clock, _tasksTokenSource.Token);
        _host.StartBody(() => RunBodyAsync(task, context));
    }

    /// <summary>
    /// Runs a task's body, then posts its end. This is the one place a body is invoked, and so the one catch-all
    /// for it: whatever escapes the body is a failure of that task and of nothing else.
    /// </summary>
    private async Task RunBodyAsync(BuiltTask task, TaskContext context)
    {
        TaskOutcome outcome;
        try
        {
            // On the context the host started the body on, so that the end of a body under a host a test pumps comes back to the
            // pump, however the body's own awaits resumed. In an app a body starts on the thread pool, with no context to keep.
            await task.Body(context).ConfigureAwait(true);
            outcome = TaskOutcome.Succeeded;
        }
        catch (Exception escaped)
        {
            outcome = TaskOutcome.UnexpectedFailure(escaped);
        }

        Inbox.Post(Input.BodyEnded(task, outcome));
    }

    /// <summary>
    /// Starts the grace period's timer on the run's clock, for <paramref name="gracePeriod"/>, the length the core's effect carries:
    /// the loop holds no grace period of its own. Its running out is an input. A clock that refuses the timer ends the grace period at
    /// once, as the input that follows, so the stop is still published before the grace end.
    /// </summary>
    private void StartGracePeriod(TimeSpan gracePeriod) => _gracePeriodTimer = StartTimer(gracePeriod, Input.GracePeriodOver);

    /// <summary>
    /// Starts a timer on the run's clock that posts <paramref name="over"/> once <paramref name="delay"/> has passed, and gives it;
    /// an unlimited delay makes no timer and posts nothing. A clock that refuses the timer has the wait run out at once: it posts
    /// <paramref name="over"/> now, carrying the refusal, which the run's loop takes after the inputs already in the inbox.
    /// </summary>
    private ITimer? StartTimer(TimeSpan delay, Input over)
    {
        if (ClockWaitRules.IsUnlimited(delay))
        {
            return null;
        }

        try
        {
            return _clock.CreateTimer(_ => Inbox.Post(over), null, delay, Timeout.InfiniteTimeSpan);
        }
        catch (Exception refused)
        {
            // The clock is the app's code, and one that refuses a timer, as the instant clock does past its guard, must not fault
            // the run: the wait it cannot measure runs out at once.
            Inbox.Post(over with { Payload = refused });
            return null;
        }
    }

    /// <summary>
    /// Lets go of the app's token and the grace period's timer, which mean nothing once the run has ended. Neither waits for a
    /// callback that is running: each only posts, and the inbox takes a post after the end and drops one after the loop has gone.
    /// </summary>
    private void LetGoOfTheTokenAndTheTimer()
    {
        _hearsTheStop.Unregister();
        LetGoOf(_gracePeriodTimer);
    }

    /// <summary>
    /// Disposes a timer of the run's clock. A timer that throws as it is disposed is let go of all the same, and what it threw is
    /// dropped: it can only post that its wait ran out, which the inbox drops once the loop has gone, as the core does once the
    /// run has ended.
    /// </summary>
    private static void LetGoOf(ITimer? timer)
    {
        try
        {
            timer?.Dispose();
        }
        catch (Exception)
        {
            // The clock is the app's code, and one whose timer throws as it is disposed must not fault the run, nor keep a run
            // that has faulted from completing its result.
        }
    }

    /// <summary>
    /// Closes the journal after a fault, so that a later run can continue it: closing it again, after the run's end closed it, does
    /// nothing. Whatever closing it throws is dropped, so that the result is still faulted with what faulted the loop.
    /// </summary>
    private void LetGoOfTheJournal()
    {
        try
        {
            _journal?.Dispose();
        }
        catch (Exception)
        {
            // The run is already faulting with the fault that matters; this one must not take its place, nor leave the app waiting.
        }
    }

    /// <summary>
    /// The run has ended: no event follows, and the loop waits for the reporters to be done, as an input, for at most the reporter
    /// wait, which starts now, on the run's clock, the event that says the run ended being queued. Its running out is an input too.
    /// With nothing to wait for, no timer is made, so a run with no busy reporter asks nothing more of its clock. A clock that
    /// refuses the timer has the wait run out at once, and each reporter it drops carries the clock's refusal.
    /// </summary>
    private void End(Exception? journalError)
    {
        _journalError = journalError;
        LetGoOfTheTokenAndTheTimer();
        var nothingToWaitFor = _delivery.Complete(() => Inbox.Post(Input.ReportersDone));
        if (!nothingToWaitFor)
        {
            _reporterWaitTimer = StartTimer(_reporterWait, Input.ReporterWaitOver);
        }
    }
}
