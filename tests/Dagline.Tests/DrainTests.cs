using Dagline.Testing;
using Dagline.TestSupport;

namespace Dagline.Tests;

/// <summary>
/// A drain: the run starts nothing more and tells no task. Each test of a drain is one scripted run that makes each thing happen
/// in the order it means, so none is repeated. A drain asked for during a stop is in <see cref="EndingEarlyTests"/>.
/// </summary>
public class DrainTests
{
    [Test]
    public async Task A_drain_lets_the_running_tasks_finish_unsignalled_and_starts_nothing_new()
    {
        var succeeds = new PausedBody();
        var fails = new PausedBody();
        var builder = new GraphBuilder();
        var succeedsTask = builder.Task("succeeds", succeeds.Body);
        var failsTask = builder.Task("fails", fails.Body);
        var queued = builder.Task("queued", _ => Task.CompletedTask);
        var then = builder.Task("then", _ => Task.CompletedTask).Requires(succeedsTask);
        var tidy = builder.Task("tidy", _ => Task.CompletedTask).After(failsTask);
        var reporter = new RecordingReporter();
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None, MaxRunningTasks = 2, Reporters = [reporter] });
        run.Pump();
        var succeedsContext = await succeeds.Started;
        var failsContext = await fails.Started;

        run.Run.Drain();
        run.Run.Drain();
        run.Pump();
        succeeds.Release();
        run.Pump();
        fails.Throw(new InvalidOperationException("the store went away"));
        var result = run.Finish(TimeSpan.Zero);

        result.Outcome.ShouldBe(RunOutcome.Stopped);
        reporter.Lines.ShouldBe(
        [
            "run started",
            "succeeds: pending -> ready",
            "fails: pending -> ready",
            "queued: pending -> ready",
            "succeeds: ready -> running",
            "fails: ready -> running",
            "drain requested",
            "succeeds: running -> succeeded",
            "then: pending -> ready",
            "fails: running -> failed",
            "tidy: pending -> ready",
            "run ended: stopped",
        ]);
        succeedsContext.CancellationToken.IsCancellationRequested.ShouldBeFalse();
        failsContext.CancellationToken.IsCancellationRequested.ShouldBeFalse();
        result.Snapshot[succeedsTask.Path].Status.ShouldBe(NodeStatus.Succeeded);
        result.Snapshot[failsTask.Path].Status.ShouldBe(NodeStatus.Failed);
        result.Snapshot[then.Path].Status.ShouldBe(NodeStatus.Ready);
        result.Snapshot[tidy.Path].Status.ShouldBe(NodeStatus.Ready);
        result.Snapshot.NeverReached.Select(task => task.Path).ShouldBe([queued.Path, then.Path, tidy.Path]);
        result.Snapshot.Stop.ShouldBeNull();
    }

    [Test]
    public void A_drain_in_which_every_running_task_succeeds_and_nothing_is_left_is_complete()
    {
        var load = new PausedBody();
        var builder = new GraphBuilder();
        builder.Task("load", load.Body);
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None });
        run.Pump();

        run.Run.Drain();
        run.PumpLoop();
        load.Release();
        var result = run.Finish(TimeSpan.Zero);

        result.Outcome.ShouldBe(RunOutcome.Complete);
        result.Snapshot.Drain.ShouldNotBeNull();
    }

    [Test]
    public void A_cancellation_exception_from_a_task_during_a_drain_is_a_failure()
    {
        var load = new PausedBody();
        var builder = new GraphBuilder();
        var loadTask = builder.Task("load", load.Body);
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None });
        run.Pump();

        run.Run.Drain();
        run.PumpLoop();
        load.Throw(new OperationCanceledException("gave up"));
        var result = run.Finish(TimeSpan.Zero);

        result.Snapshot[loadTask.Path].Status.ShouldBe(NodeStatus.Failed);
    }

    [Test]
    public async Task A_drained_run_on_a_journal_is_listed_stopped_and_a_continuing_run_keeps_its_successes_and_runs_the_rest()
    {
        using var temporary = new TemporaryDirectory();
        var load = new PausedBody();
        var builder = new GraphBuilder();
        var loadTask = builder.Task("load", load.Body);
        var publish = builder.Task("publish", _ => Task.CompletedTask).Requires(loadTask);
        var graph = builder.Build();
        var run = ScriptedRun.Start(graph, new RunOptions { Journal = QuickJournal.New(temporary.Path) });
        run.Pump();

        run.Run.Drain();
        run.PumpLoop();
        load.Release();
        var first = run.Finish(TimeSpan.Zero);
        var listed = (await Journals.ListAsync(temporary.Path)).Journals.ShouldHaveSingleItem();
        var next = ScriptedRun.Start(graph, new RunOptions { Journal = QuickJournal.Continue(temporary.Path, listed.Id) }).Finish(TimeSpan.Zero);

        first.Outcome.ShouldBe(RunOutcome.Stopped);
        first.Snapshot.NeverReached.Select(task => task.Path).ShouldBe([publish.Path]);
        listed.Ending.ShouldBe(JournalEnding.Stopped);
        listed.Counts[NodeStatus.Succeeded].ShouldBe(1);
        next.Outcome.ShouldBe(RunOutcome.Complete);
        next.Snapshot[loadTask.Path].IsEarlierSuccess.ShouldBeTrue();
        next.Snapshot[publish.Path].Status.ShouldBe(NodeStatus.Succeeded);
    }

    [Test]
    public void The_snapshot_carries_the_drain_from_the_drain_requested_event_on()
    {
        var load = new PausedBody();
        var builder = new GraphBuilder();
        builder.Task("load", load.Body);
        var reporter = new RecordingReporter();
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None, Reporters = [reporter] });
        run.Pump();

        run.Run.Drain();
        run.PumpLoop();
        load.Release();
        var result = run.Finish(TimeSpan.Zero);

        var events = reporter.Events;
        var snapshots = reporter.Snapshots;
        var drainAt = events.ToList().FindIndex(runEvent => runEvent is DrainRequested);
        drainAt.ShouldBeGreaterThan(0);
        snapshots.Take(drainAt).ShouldAllBe(snapshot => snapshot.Drain == null);
        snapshots.Skip(drainAt).ShouldAllBe(snapshot => snapshot.Drain != null && snapshot.Drain.RequestedAt == events[drainAt].At);
        result.Snapshot.Drain.ShouldBe(snapshots[drainAt].Drain);
    }

    [Test]
    public void A_stop_after_a_drain_is_published_after_it_and_signals_the_running_tasks()
    {
        var load = new StoppedBody();
        var builder = new GraphBuilder();
        var loadTask = builder.Task("load", load.Body);
        builder.Task("queued", _ => Task.CompletedTask);
        var reporter = new RecordingReporter();
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None, MaxRunningTasks = 1, Reporters = [reporter] });
        run.Pump();

        run.Run.Drain();
        run.Pump();
        run.Run.Stop();
        var result = run.Finish(TimeSpan.Zero);

        result.Outcome.ShouldBe(RunOutcome.Stopped);
        reporter.Lines.ShouldBe(
        [
            "run started",
            "load: pending -> ready",
            "queued: pending -> ready",
            "load: ready -> running",
            "drain requested",
            "stop requested",
            "load: running -> cancelled",
            "run ended: stopped",
        ]);
        result.Snapshot[loadTask.Path].Status.ShouldBe(NodeStatus.Cancelled);
        result.Snapshot.Drain.ShouldNotBeNull();
        result.Snapshot.Stop.ShouldNotBeNull();
    }

    [Test]
    public async Task Invalid_options_still_throw_with_a_stop_already_made()
    {
        var builder = new GraphBuilder();
        builder.Task("load", _ => Task.CompletedTask);
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();

        Should.Throw<RunConfigurationException>(
            () => { _ = Runner.Start(builder.Build(), new RunOptions { Journal = Journal.None, MaxRunningTasks = 0 }, stop.Token); });
    }
}
