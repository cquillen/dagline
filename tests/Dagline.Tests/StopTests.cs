using Dagline.Testing;
using Dagline.TestSupport;

namespace Dagline.Tests;

/// <summary>
/// A stop: the run's token, or a call to stop, starts nothing more and signals the running tasks. Each test of a run that a stop
/// ends is one scripted run that makes each thing happen in the order it means, so none is repeated.
/// </summary>
public class StopTests
{
    [Test]
    public async Task A_token_cancelled_before_the_run_starts_starts_nothing_and_the_run_is_stopped()
    {
        var load = new PausedBody();
        var builder = new GraphBuilder();
        var loadTask = builder.Task("load", load.Body);
        var verify = builder.Task("verify", _ => Task.CompletedTask);
        var publish = builder.Task("publish", _ => Task.CompletedTask).Requires(loadTask);
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();
        var reporter = new RecordingReporter();

        var result = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None, Reporters = [reporter] }, stop.Token).Finish(TimeSpan.Zero);

        result.Outcome.ShouldBe(RunOutcome.Stopped);
        reporter.Lines.ShouldBe(
        [
            "run started",
            "load: pending -> ready",
            "verify: pending -> ready",
            "stop requested",
            "run ended: stopped",
        ]);
        load.Started.IsCompleted.ShouldBeFalse();
        result.Snapshot.NeverReached.Select(task => task.Path).ShouldBe([loadTask.Path, verify.Path, publish.Path]);
        result.Snapshot.Cancelled.ShouldBeEmpty();
        result.Snapshot[publish.Path].Status.ShouldBe(NodeStatus.Pending);
    }

    [Test]
    public async Task A_run_given_a_token_that_is_never_cancelled_runs_to_its_end()
    {
        var builder = new GraphBuilder();
        var load = builder.Task("load", _ => Task.CompletedTask);
        builder.Task("publish", _ => Task.CompletedTask).Requires(load);
        var reporter = new RecordingReporter();
        using var stop = new CancellationTokenSource();

        var result = await Runner.RunAsync(
            builder.Build(),
            new RunOptions { Journal = Journal.None, Reporters = [reporter] },
            stop.Token);

        result.Outcome.ShouldBe(RunOutcome.Complete);
        reporter.Lines.ShouldNotContain("stop requested");
        reporter.Lines.ShouldNotContain("drain requested");
        result.Snapshot.Stop.ShouldBeNull();
        result.Snapshot.Drain.ShouldBeNull();
        result.Snapshot.NeverReached.ShouldBeEmpty();
    }

    [Test]
    public async Task An_empty_graph_with_a_stop_is_complete()
    {
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();
        var reporter = new RecordingReporter();

        var result = await Runner.RunAsync(new GraphBuilder().Build(), new RunOptions { Journal = Journal.None, Reporters = [reporter] }, cancellationToken: stop.Token);

        result.Outcome.ShouldBe(RunOutcome.Complete);
        reporter.Lines.ShouldBe(["run started", "stop requested", "run ended: complete"]);
    }

    [Test]
    public async Task After_a_stop_nothing_starts_and_running_tasks_see_their_token_signalled()
    {
        var honour = new StoppedBody();
        var finish = new StoppedBody(_ => { });
        var builder = new GraphBuilder();
        var honourTask = builder.Task("honour", honour.Body);
        var finishTask = builder.Task("finish", finish.Body);
        var queued = builder.Task("queued", _ => Task.CompletedTask);
        var then = builder.Task("then", _ => Task.CompletedTask).Requires(finishTask);
        var needs = builder.Task("needs", _ => Task.CompletedTask).Requires(honourTask);
        var tidy = builder.Task("tidy", _ => Task.CompletedTask).After(honourTask);
        var reporter = new RecordingReporter();
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None, MaxRunningTasks = 2, Reporters = [reporter] });
        run.Pump();

        run.Run.Stop();
        var result = run.Finish(TimeSpan.Zero);

        result.Outcome.ShouldBe(RunOutcome.Stopped);
        // Both bodies end in one pump, in the order the token runs its callbacks, so only what follows the stop is asserted, in any order.
        reporter.Lines.Take(7).ShouldBe(
        [
            "run started",
            "honour: pending -> ready",
            "finish: pending -> ready",
            "queued: pending -> ready",
            "honour: ready -> running",
            "finish: ready -> running",
            "stop requested",
        ]);
        reporter.Lines.Skip(7).SkipLast(1).ShouldBe(
            ["finish: running -> succeeded", "then: pending -> ready", "honour: running -> cancelled", "tidy: pending -> ready"],
            ignoreOrder: true);
        reporter.Lines[^1].ShouldBe("run ended: stopped");

        var snapshot = result.Snapshot;
        snapshot[honourTask.Path].Status.ShouldBe(NodeStatus.Cancelled);
        snapshot[finishTask.Path].Status.ShouldBe(NodeStatus.Succeeded);
        snapshot[queued.Path].Status.ShouldBe(NodeStatus.Ready);
        snapshot[then.Path].Status.ShouldBe(NodeStatus.Ready);
        snapshot[needs.Path].Status.ShouldBe(NodeStatus.Pending);
        snapshot[tidy.Path].Status.ShouldBe(NodeStatus.Ready);
        snapshot.Cancelled.Select(task => task.Path).ShouldBe([honourTask.Path]);
        snapshot.NeverReached.Select(task => task.Path).ShouldBe([queued.Path, then.Path, needs.Path, tidy.Path]);
        (await honour.Started).CancellationToken.IsCancellationRequested.ShouldBeTrue();
    }

    [Test]
    public void A_body_that_ends_with_any_cancellation_exception_after_a_stop_is_cancelled()
    {
        var ownToken = new StoppedBody(_ => throw new OperationCanceledException(new CancellationToken(canceled: true)));
        var noToken = new StoppedBody(_ => throw new TaskCanceledException("gave up"));
        var builder = new GraphBuilder();
        var ownTokenTask = builder.Task("own-token", ownToken.Body);
        var noTokenTask = builder.Task("no-token", noToken.Body);
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None });
        run.Pump();

        run.Run.Stop();
        var result = run.Finish(TimeSpan.Zero);

        result.Outcome.ShouldBe(RunOutcome.Stopped);
        result.Snapshot[ownTokenTask.Path].Status.ShouldBe(NodeStatus.Cancelled);
        result.Snapshot[ownTokenTask.Path].Failure.ShouldBeNull();
        result.Snapshot[noTokenTask.Path].Status.ShouldBe(NodeStatus.Cancelled);
    }

    [Test]
    public void A_body_that_throws_anything_else_after_a_stop_is_failed_and_blocks_its_dependents()
    {
        var load = new StoppedBody(_ => throw new InvalidOperationException("the store went away"));
        var builder = new GraphBuilder();
        var loadTask = builder.Task("load", load.Body);
        builder.Task("publish", _ => Task.CompletedTask).Requires(loadTask);
        var reporter = new RecordingReporter();
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None, Reporters = [reporter] });
        run.Pump();

        run.Run.Stop();
        var result = run.Finish(TimeSpan.Zero);

        result.Outcome.ShouldBe(RunOutcome.Stopped);
        reporter.Lines.ShouldBe(
        [
            "run started",
            "load: pending -> ready",
            "load: ready -> running",
            "stop requested",
            "load: running -> failed",
            "publish: pending -> blocked",
            "run ended: stopped",
        ]);
        result.Snapshot[loadTask.Path].Failure.ShouldBe(FailureKind.Unexpected);
        result.Snapshot[loadTask.Path].Message.ShouldBe("the store went away");
        result.Snapshot.NeverReached.ShouldBeEmpty();
    }

    [Test]
    public void A_reported_failure_followed_by_a_cancellation_after_a_stop_is_a_reported_failure()
    {
        var load = new StoppedBody(context =>
        {
            _ = context.Fail("entity 7 has no owner");
            context.CancellationToken.ThrowIfCancellationRequested();
        });
        var builder = new GraphBuilder();
        var loadTask = builder.Task("load", load.Body);
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None });
        run.Pump();

        run.Run.Stop();
        var result = run.Finish(TimeSpan.Zero);

        var failed = result.Snapshot[loadTask.Path];
        failed.Status.ShouldBe(NodeStatus.Failed);
        failed.Failure.ShouldBe(FailureKind.Reported);
        failed.Message.ShouldBe("entity 7 has no owner");
    }

    [Test]
    public void A_cancelled_task_keeps_its_message_detail_warnings_and_frozen_progress()
    {
        var load = new StoppedBody(context =>
        {
            context.SetStatusText("loading entities");
            context.SetCount(40, 100);
            context.AddWarning("entity 9 has no region");
            context.SetMessage("loaded 40 of 100 entities");
            context.AddDetail("stopped at entity 41");
            context.CancellationToken.ThrowIfCancellationRequested();
        });
        var builder = new GraphBuilder();
        var loadTask = builder.Task("load", load.Body);
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None });
        run.Pump();

        run.Run.Stop();
        var result = run.Finish(TimeSpan.Zero);

        var cancelled = result.Snapshot[loadTask.Path];
        cancelled.Status.ShouldBe(NodeStatus.Cancelled);
        cancelled.StatusText.ShouldBe("loading entities");
        cancelled.Count.ShouldBe(40);
        cancelled.Total.ShouldBe(100);
        cancelled.Warnings.ShouldBe(["entity 9 has no region"]);
        cancelled.Message.ShouldBe("loaded 40 of 100 entities");
        cancelled.Detail.ShouldBe(["stopped at entity 41"]);
        cancelled.Settled.ShouldNotBeNull();
    }

    [Test]
    public void A_settled_group_with_a_cancelled_task_is_cancelled_and_one_with_a_task_never_reached_does_not_settle()
    {
        var load = new StoppedBody();
        var builder = new GraphBuilder();
        var extract = builder.Group("extract");
        var loadTask = extract.Task("load", load.Body);
        extract.Task("verify", _ => Task.CompletedTask);
        var publish = builder.Group("publish");
        publish.Task("send", _ => Task.CompletedTask).Requires(loadTask);
        var reporter = new RecordingReporter();
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None, Reporters = [reporter] });
        run.Pump();

        reporter.Lines.ShouldContain("extract/verify: running -> succeeded");
        run.Run.Stop();
        var result = run.Finish(TimeSpan.Zero);

        reporter.Lines.ShouldContain("group extract settled: cancelled");
        reporter.Lines.ShouldNotContain(line => line.StartsWith("group publish", StringComparison.Ordinal));
        result.Snapshot[extract.Path].Status.ShouldBe(NodeStatus.Cancelled);
        result.Snapshot[publish.Path].Status.ShouldBe(NodeStatus.Pending);
    }

    [Test]
    public void A_settled_group_is_failed_before_cancelled_and_cancelled_before_blocked()
    {
        var firstSlow = new StoppedBody();
        var secondSlow = new StoppedBody();
        var builder = new GraphBuilder();
        var check = builder.Task("check", context => throw context.Fail("bad data"));
        var failedAndCancelled = builder.Group("shard-1");
        failedAndCancelled.Task("verify", context => throw context.Fail("entity 3 has a bad date"));
        failedAndCancelled.Task("load", firstSlow.Body);
        var cancelledAndBlocked = builder.Group("shard-2");
        cancelledAndBlocked.Task("load", secondSlow.Body);
        cancelledAndBlocked.Task("publish", _ => Task.CompletedTask).Requires(check);
        var reporter = new RecordingReporter();
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None, Reporters = [reporter] });
        run.Pump();

        reporter.Lines.ShouldContain("shard-2/publish: pending -> blocked");
        reporter.Lines.ShouldContain("shard-1/verify: running -> failed");
        run.Run.Stop();
        var result = run.Finish(TimeSpan.Zero);

        result.Snapshot[failedAndCancelled.Path].Status.ShouldBe(NodeStatus.Failed);
        result.Snapshot[cancelledAndBlocked.Path].Status.ShouldBe(NodeStatus.Cancelled);
        reporter.Lines.ShouldContain("group shard-1 settled: failed");
        reporter.Lines.ShouldContain("group shard-2 settled: cancelled");
        result.Snapshot[check.Path].Status.ShouldBe(NodeStatus.Failed);
    }

    [Test]
    public void A_run_in_which_every_task_succeeds_despite_a_stop_is_complete()
    {
        var load = new StoppedBody(_ => { });
        var builder = new GraphBuilder();
        builder.Task("load", load.Body);
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None });
        run.Pump();

        run.Run.Stop();
        var result = run.Finish(TimeSpan.Zero);

        result.Outcome.ShouldBe(RunOutcome.Complete);
        result.Snapshot.Stop.ShouldNotBeNull();
    }

    [Test]
    public void The_snapshot_carries_the_stop_from_the_stop_requested_event_on_and_never_reached_only_once_the_run_has_ended()
    {
        var load = new StoppedBody();
        var builder = new GraphBuilder();
        var loadTask = builder.Task("load", load.Body);
        var publish = builder.Task("publish", _ => Task.CompletedTask).Requires(loadTask);
        var reporter = new RecordingReporter();
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None, Reporters = [reporter] });
        run.Pump();

        run.Run.Stop();
        var result = run.Finish(TimeSpan.Zero);

        var events = reporter.Events;
        var snapshots = reporter.Snapshots;
        var stopAt = events.ToList().FindIndex(runEvent => runEvent is StopRequested);
        var requested = (StopRequested)events[stopAt];
        snapshots.Take(stopAt).ShouldAllBe(snapshot => snapshot.Stop == null);
        snapshots.Skip(stopAt).ShouldAllBe(snapshot => snapshot.Stop != null && snapshot.Stop.RequestedAt == requested.At);
        snapshots.SkipLast(1).ShouldAllBe(snapshot => snapshot.NeverReached.Count == 0);
        result.Snapshot.NeverReached.Select(task => task.Path).ShouldBe([publish.Path]);
        result.Snapshot.Stop.ShouldBe(snapshots[stopAt].Stop);
    }

    [Test]
    public async Task A_token_passed_to_a_second_run_after_the_first_has_ended_stops_that_run_from_its_start()
    {
        var load = new StoppedBody();
        var builder = new GraphBuilder();
        builder.Task("load", load.Body);
        var graph = builder.Build();
        using var stop = new CancellationTokenSource();
        var first = ScriptedRun.Start(graph, new RunOptions { Journal = Journal.None }, stop.Token);
        first.Pump();

        await stop.CancelAsync();
        first.Finish(TimeSpan.Zero).Outcome.ShouldBe(RunOutcome.Stopped);
        var reporter = new RecordingReporter();
        var second = ScriptedRun.Start(graph, new RunOptions { Journal = Journal.None, Reporters = [reporter] }, stop.Token).Finish(TimeSpan.Zero);

        second.Outcome.ShouldBe(RunOutcome.Stopped);
        reporter.Lines.ShouldBe(["run started", "load: pending -> ready", "stop requested", "run ended: stopped"]);
    }

    [Test]
    public void A_stop_the_app_asks_for_has_the_reason_app_asked_from_the_snapshot_handed_with_it_on()
    {
        var slow = new StoppedBody();
        var builder = new GraphBuilder();
        builder.Task("slow", slow.Body);
        var reporter = new RecordingReporter();
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None, Reporters = [reporter] });
        run.Pump();
        var beforeTheStop = run.Run.Current;

        run.Run.Stop();
        var result = run.Finish(TimeSpan.Zero);

        beforeTheStop.Stop.ShouldBeNull();
        var requested = reporter.Events.ToList().FindIndex(runEvent => runEvent is StopRequested);
        reporter.Snapshots.Take(requested).ShouldAllBe(snapshot => snapshot.Stop == null);
        reporter.Snapshots.Skip(requested).Select(snapshot => snapshot.Stop!.Reason).Distinct().ShouldBe([StopReason.AppAsked]);
        result.Snapshot.Stop!.Reason.ShouldBe(StopReason.AppAsked);
    }

    [Test]
    public async Task A_token_cancelled_before_the_run_starts_is_a_stop_with_the_reason_app_asked()
    {
        var builder = new GraphBuilder();
        builder.Task("load", _ => Task.CompletedTask);
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();

        var result = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None }, stop.Token).Finish(TimeSpan.Zero);

        result.Snapshot.Stop!.Reason.ShouldBe(StopReason.AppAsked);
    }
}
