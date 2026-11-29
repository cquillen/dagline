using Dagline.Testing;
using Dagline.TestSupport;
using Microsoft.Extensions.Time.Testing;

namespace Dagline.Tests;

/// <summary>
/// What a task says about itself (ADR 0015): a kept warning, a wait, the message, a detail line and a reported
/// failure are inputs, applied when the loop takes them, and progress is a sample, read by whoever builds a snapshot. Each test is
/// scripted on the test's own thread, so it states when the loop applies what.
/// </summary>
public class TaskReportTests
{
    [Test]
    public async Task A_kept_warning_is_not_in_the_current_snapshot_when_the_call_returns_and_is_once_the_loop_has_applied_it()
    {
        var load = new PausedBody();
        var builder = new GraphBuilder();
        var loadTask = builder.Task("load", load.Body);
        var reporter = new RecordingReporter();
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None, Reporters = [reporter] });
        run.Pump();
        var context = await load.Started;

        context.AddWarning("entity 9 has no region");
        var whenTheCallReturns = run.Run.Current[loadTask.Path];
        run.PumpLoop().ShouldBe(1);
        var onceApplied = run.Run.Current[loadTask.Path];
        load.Release();
        run.Finish(TimeSpan.Zero);

        whenTheCallReturns.Warnings.ShouldBeEmpty();
        onceApplied.Warnings.ShouldBe(["entity 9 has no region"]);
        reporter.Lines.ShouldBe(
        [
            "run started",
            "load: pending -> ready",
            "load: ready -> running",
            "warning load: entity 9 has no region",
            "load: running -> succeeded",
            "run ended: complete",
        ]);
    }

    [Test]
    public async Task Overlapping_waiting_scopes_give_one_begin_and_one_end_however_they_overlap()
    {
        var job = new PausedBody();
        var builder = new GraphBuilder();
        var jobTask = builder.Task("job", job.Body);
        var reporter = new RecordingReporter();
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None, Reporters = [reporter] });
        run.Pump();
        var context = await job.Started;

        var first = context.BeginWaiting("job 17 to finish");
        var second = context.BeginWaiting("job 18 to finish");
        first.Dispose();
        run.Pump();
        var whileTheSecondIsOpen = run.Run.Current[jobTask.Path];
        second.Dispose();
        second.Dispose();
        run.Pump();
        var onceBothHaveClosed = run.Run.Current[jobTask.Path];
        job.Release();
        run.Finish(TimeSpan.Zero);

        whileTheSecondIsOpen.WaitingText.ShouldBe("job 17 to finish");
        onceBothHaveClosed.WaitingSince.ShouldBeNull();
        var waits = reporter.Events.OfType<WaitingChanged>().ToList();
        whileTheSecondIsOpen.WaitingSince.ShouldBe(waits[0].At);
        (waits[^1].Waiting, waits[^1].Text, waits[^1].Since).ShouldBe((false, "job 17 to finish", waits[0].At));
        reporter.Lines.ShouldBe(
        [
            "run started",
            "job: pending -> ready",
            "job: ready -> running",
            "waiting job: job 17 to finish",
            "waited job",
            "job: running -> succeeded",
            "run ended: complete",
        ]);
    }

    [Test]
    public async Task A_task_that_settles_with_a_wait_open_stops_waiting_just_before_it_settles()
    {
        var job = new PausedBody();
        var builder = new GraphBuilder();
        var jobTask = builder.Task("job", job.Body);
        var reporter = new RecordingReporter();
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None, Reporters = [reporter] });
        run.Pump();
        var context = await job.Started;

        var leftOpen = context.BeginWaiting("job 17 to finish");
        run.Pump();
        job.Release();
        var result = run.Finish(TimeSpan.Zero);
        leftOpen.Dispose();
        run.Pump();

        reporter.Lines.ShouldBe(
        [
            "run started",
            "job: pending -> ready",
            "job: ready -> running",
            "waiting job: job 17 to finish",
            "waited job",
            "job: running -> succeeded",
            "run ended: complete",
        ]);
        var settled = reporter.Events.OfType<TaskStatusChanged>().Single(changed => changed.To is NodeStatus.Succeeded);
        reporter.Events.OfType<WaitingChanged>().Last().At.ShouldBe(settled.At);
        (settled.Node.WaitingSince, settled.Node.WaitingText).ShouldBe((null, null));
        (result.Snapshot[jobTask.Path].WaitingSince, result.Snapshot[jobTask.Path].WaitingText).ShouldBe((null, null));
    }

    [Test]
    public async Task The_message_and_detail_lines_are_no_event_and_show_once_the_loop_has_applied_them_and_found_its_inbox_empty()
    {
        var load = new PausedBody();
        var builder = new GraphBuilder();
        var loadTask = builder.Task("load", load.Body);
        var reporter = new RecordingReporter();
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None, Reporters = [reporter] });
        run.Pump();
        var context = await load.Started;
        var eventsBefore = reporter.Events.Count;

        context.SetMessage("checking entities");
        context.AddDetail("tenant-a: 25 entities", "tenant-b: none");
        context.SetMessage("checked 40 entities");
        var whenTheCallsReturn = run.Run.Current[loadTask.Path];
        run.PumpLoop().ShouldBe(1);
        var onceApplied = run.Run.Current[loadTask.Path];
        run.Pump();
        var eventsAfter = reporter.Events.Count;
        load.Release();
        var result = run.Finish(TimeSpan.Zero);

        whenTheCallsReturn.Message.ShouldBeNull();
        whenTheCallsReturn.Detail.ShouldBeEmpty();
        onceApplied.Message.ShouldBe("checked 40 entities");
        onceApplied.Detail.ShouldBe(["tenant-a: 25 entities", "tenant-b: none"]);
        eventsAfter.ShouldBe(eventsBefore);
        result.Snapshot[loadTask.Path].Message.ShouldBe("checked 40 entities");
    }

    [Test]
    public async Task A_reported_failure_is_applied_in_the_order_of_the_calls_and_wins_over_the_bodys_end()
    {
        var load = new PausedBody();
        var builder = new GraphBuilder();
        var loadTask = builder.Task("load", load.Body);
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None });
        run.Pump();
        var context = await load.Started;

        context.SetMessage("checking entities");
        context.Fail("2 bad entities", "entity 3: missing owner");
        context.AddDetail("entity 17: bad date");
        load.Release();
        var result = run.Finish(TimeSpan.Zero);

        var failed = result.Snapshot[loadTask.Path];
        failed.Status.ShouldBe(NodeStatus.Failed);
        failed.Failure.ShouldBe(FailureKind.Reported);
        failed.Message.ShouldBe("2 bad entities");
        failed.Detail.ShouldBe(["entity 3: missing owner", "entity 17: bad date"]);
    }

    [Test]
    public async Task Progress_is_never_posted_and_shows_on_the_next_read_of_the_current_snapshot()
    {
        var load = new PausedBody();
        var builder = new GraphBuilder();
        var shard = builder.Group("shard-1");
        var loadTask = shard.Task("load", load.Body);
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None });
        run.Pump();
        var context = await load.Started;
        var beforeTheProgress = run.Run.Current;

        context.SetStatusText("loading entities");
        context.SetCount(17, 40);
        var turns = run.PumpLoop();
        var afterTheProgress = run.Run.Current;
        var readAgain = run.Run.Current;
        load.Release();
        run.Finish(TimeSpan.Zero);

        turns.ShouldBe(0);
        afterTheProgress[loadTask.Path].StatusText.ShouldBe("loading entities");
        afterTheProgress[loadTask.Path].Count.ShouldBe(17);
        afterTheProgress[loadTask.Path].Total.ShouldBe(40);
        Shown(afterTheProgress[shard.Path]).ShouldBe(Shown(beforeTheProgress[shard.Path]));
        afterTheProgress[shard.Path].Counts.ByStatus().ShouldBe(beforeTheProgress[shard.Path].Counts.ByStatus());
        Shown(readAgain[loadTask.Path]).ShouldBe(Shown(afterTheProgress[loadTask.Path]));
    }

    [Test]
    public async Task The_snapshot_handed_with_an_event_shows_each_running_tasks_progress_as_sampled_for_the_step_its_event_is_published_in()
    {
        var load = new PausedBody();
        var verify = new PausedBody();
        var builder = new GraphBuilder();
        var loadTask = builder.Task("load", load.Body);
        var verifyTask = builder.Task("verify", verify.Body);
        var reporter = new RecordingReporter();
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None, Reporters = [reporter] });
        run.Pump();
        var loadContext = await load.Started;
        var verifyContext = await verify.Started;

        loadContext.SetCount(17, 40);
        verifyContext.AddWarning("entity 9 has no region");
        run.Pump();
        loadContext.SetCount(18, 40);
        verify.Release();
        run.Pump();
        load.Release();
        run.Finish(TimeSpan.Zero);

        var lines = reporter.Lines.ToList();
        reporter.Snapshots[lines.IndexOf("warning verify: entity 9 has no region")][loadTask.Path].Count.ShouldBe(17);
        reporter.Snapshots[lines.IndexOf("verify: running -> succeeded")][loadTask.Path].Count.ShouldBe(18);
        reporter.Snapshots[lines.IndexOf("verify: running -> succeeded")][verifyTask.Path].Count.ShouldBeNull();
    }

    [Test]
    public void Progress_is_frozen_when_its_task_settles_and_a_report_on_a_task_that_is_not_running_changes_nothing()
    {
        var verify = new PausedBody();
        TaskContext? loadContext = null;
        var builder = new GraphBuilder();
        var loadTask = builder.Task("load", context =>
        {
            loadContext = context;
            context.SetStatusText("loading entities");
            context.SetCount(40, 40);
            return Task.CompletedTask;
        });
        builder.Task("verify", verify.Body).After(loadTask);
        var reporter = new RecordingReporter();
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None, Reporters = [reporter] });
        run.Pump();
        var settled = run.Run.Current[loadTask.Path];

        loadContext!.SetStatusText("still loading");
        loadContext.SetCount(1, 2);
        loadContext.AddWarning("a late warning");
        loadContext.SetMessage("a late message");
        loadContext.AddDetail("a late line");
        loadContext.Fail("a late failure");
        loadContext.BeginWaiting("a late wait").Dispose();
        var turns = run.Pump();
        var afterTheLateReports = run.Run.Current[loadTask.Path];
        verify.Release();
        var result = run.Finish(TimeSpan.Zero);

        settled.Status.ShouldBe(NodeStatus.Succeeded);
        settled.StatusText.ShouldBe("loading entities");
        settled.Count.ShouldBe(40);
        reporter.Events.OfType<TaskStatusChanged>().Single(changed => changed.To is NodeStatus.Succeeded && changed.Node.Path == loadTask.Path)
            .Node.StatusText.ShouldBe("loading entities");
        turns.ShouldBeGreaterThan(0);
        Shown(afterTheLateReports).ShouldBe(Shown(settled));
        Shown(result.Snapshot[loadTask.Path]).ShouldBe(Shown(settled));
    }

    [Test]
    public async Task A_count_beyond_the_kept_shows_only_once_the_kept_are_applied_and_a_tasks_warning_count_and_its_groups_always_agree()
    {
        var load = new PausedBody();
        var builder = new GraphBuilder();
        var shard = builder.Group("shard-1");
        var tenant = shard.Group("tenant-a");
        var loadTask = tenant.Task("load", load.Body);
        var reporter = new RecordingReporter();
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None, Reporters = [reporter] });
        run.Pump();
        var context = await load.Started;

        for (var entity = 1; entity <= 103; entity++)
        {
            context.AddWarning($"entity {entity} has no region");
            context.AddDetail($"entity {entity}: missing owner");
        }

        var beforeTheLoop = run.Run.Current;
        run.Pump();
        var onceApplied = run.Run.Current;
        load.Release();
        var result = run.Finish(TimeSpan.Zero);

        foreach (var snapshot in reporter.Snapshots.Append(beforeTheLoop).Append(onceApplied))
        {
            var task = snapshot[loadTask.Path];
            snapshot[tenant.Path].WarningCount.ShouldBe(task.WarningCount);
            snapshot[shard.Path].WarningCount.ShouldBe(task.WarningCount);
            if (task.Warnings.Count < 100)
            {
                task.WarningsOmitted.ShouldBe(0);
            }

            if (task.Detail.Count < 100)
            {
                task.DetailOmitted.ShouldBe(0);
            }
        }

        beforeTheLoop[loadTask.Path].WarningCount.ShouldBe(0);
        (onceApplied[loadTask.Path].Warnings.Count, onceApplied[loadTask.Path].WarningsOmitted).ShouldBe((100, 3));
        (onceApplied[loadTask.Path].Detail.Count, onceApplied[loadTask.Path].DetailOmitted).ShouldBe((100, 3));
        reporter.Events.OfType<WarningAdded>().Count().ShouldBe(100);
        result.Snapshot[loadTask.Path].WarningsOmitted.ShouldBe(3);
        result.Snapshot[loadTask.Path].DetailOmitted.ShouldBe(3);
        result.Snapshot[shard.Path].WarningCount.ShouldBe(103);
        result.Snapshot.WarningCount.ShouldBe(103);
    }

    [Test]
    public async Task A_wait_carries_the_time_the_loop_applied_it_and_its_task_keeps_its_progress_and_stays_running_as_its_group_does()
    {
        var runStart = new DateTimeOffset(2026, 11, 11, 4, 12, 0, TimeSpan.Zero);
        var clock = new FakeTimeProvider(runStart);
        var job = new PausedBody();
        var builder = new GraphBuilder();
        var shard = builder.Group("shard-1");
        var jobTask = shard.Task("job", job.Body);
        var reporter = new RecordingReporter();
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None, TimeProvider = clock, Reporters = [reporter] });
        run.Pump();
        var context = await job.Started;

        var scope = context.BeginWaiting("job 17 to finish");
        clock.Advance(TimeSpan.FromSeconds(2));
        context.SetCount(40, 100);
        run.Pump();
        var waiting = run.Run.Current;
        scope.Dispose();
        clock.Advance(TimeSpan.FromSeconds(98));
        run.Pump();
        job.Release();
        var result = run.Finish(TimeSpan.Zero);

        waiting[jobTask.Path].Status.ShouldBe(NodeStatus.Running);
        waiting[jobTask.Path].WaitingSince.ShouldBe(runStart.AddSeconds(2));
        waiting[jobTask.Path].WaitingText.ShouldBe("job 17 to finish");
        waiting[jobTask.Path].Count.ShouldBe(40);
        waiting[shard.Path].Status.ShouldBe(NodeStatus.Running);
        waiting[shard.Path].Counts[NodeStatus.Running].ShouldBe(1);
        waiting.Counts[NodeStatus.Running].ShouldBe(1);
        waiting.RunningTasks.InUse.ShouldBe(1);
        var waits = reporter.Events.OfType<WaitingChanged>().ToList();
        waits.Select(wait => (wait.At, wait.Waiting, wait.Since)).ShouldBe(
        [
            (runStart.AddSeconds(2), true, runStart.AddSeconds(2)),
            (runStart.AddSeconds(100), false, runStart.AddSeconds(2)),
        ]);
        result.Outcome.ShouldBe(RunOutcome.Complete);
        result.Snapshot[shard.Path].Status.ShouldBe(NodeStatus.Succeeded);
    }

    [Test]
    public async Task Progress_is_frozen_when_the_run_lets_go_of_its_task_and_nothing_its_body_reports_afterwards_shows()
    {
        var load = new PausedBody();
        var builder = new GraphBuilder();
        var loadTask = builder.Task("load", load.Body);
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None, GracePeriod = TimeSpan.Zero });
        run.Pump();
        var context = await load.Started;

        context.SetCount(17, 40);
        run.Run.Stop();
        run.Pump();
        var letGo = run.Run.Current[loadTask.Path];
        context.SetCount(18, 40);
        context.AddWarning("a late warning");
        context.SetMessage("a late message");
        run.Pump();
        var afterTheLateReports = run.Run.Current[loadTask.Path];
        load.Release();
        var result = run.Finish(TimeSpan.Zero);

        letGo.Status.ShouldBe(NodeStatus.Cancelled);
        letGo.Count.ShouldBe(17);
        Shown(afterTheLateReports).ShouldBe(Shown(letGo));
        Shown(result.Snapshot[loadTask.Path]).ShouldBe(Shown(letGo));
    }

    [Test]
    public async Task A_group_counts_the_waiting_tasks_beneath_it_as_the_loop_applies_their_waits_and_not_once_they_settle()
    {
        var firstPoll = new PausedBody();
        var secondPoll = new PausedBody();
        var builder = new GraphBuilder();
        var shard = builder.Group("shard-1");
        var tenant = shard.Group("tenant-a");
        tenant.Task("poll-a", firstPoll.Body);
        shard.Task("poll-b", secondPoll.Body);
        var reporter = new RecordingReporter();
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None, Reporters = [reporter] });
        run.Pump();
        var first = await firstPoll.Started;
        var second = await secondPoll.Started;

        var firstWait = first.BeginWaiting("job 17");
        var whenTheCallReturns = run.Run.Current;
        run.Pump();
        var oneWaiting = run.Run.Current;
        using var secondWait = second.BeginWaiting("job 18");
        run.Pump();
        var bothWaiting = run.Run.Current;
        firstWait.Dispose();
        run.Pump();
        var oneWaitingAgain = run.Run.Current;
        secondPoll.Release();
        firstPoll.Release();
        var result = run.Finish(TimeSpan.Zero);

        whenTheCallReturns[tenant.Path].Counts.Waiting.ShouldBe(0);
        (whenTheCallReturns[shard.Path].IsWorking, whenTheCallReturns[tenant.Path].IsWorking).ShouldBe((true, true));
        (oneWaiting[tenant.Path].Counts.Waiting, oneWaiting[shard.Path].Counts.Waiting, oneWaiting.Counts.Waiting).ShouldBe((1, 1, 1));
        oneWaiting[shard.Path].Counts.Working.ShouldBe(1);
        (oneWaiting[tenant.Path].IsWaiting, oneWaiting[tenant.Path].IsWorking).ShouldBe((true, false));
        (oneWaiting[shard.Path].IsWaiting, oneWaiting[shard.Path].IsWorking).ShouldBe((false, true));
        (bothWaiting[shard.Path].Counts.Waiting, bothWaiting.Counts.Waiting, bothWaiting.Counts.Working).ShouldBe((2, 2, 0));
        (bothWaiting[shard.Path].IsWaiting, bothWaiting[shard.Path].IsWorking).ShouldBe((true, false));
        (oneWaitingAgain[tenant.Path].Counts.Waiting, oneWaitingAgain[shard.Path].Counts.Waiting).ShouldBe((0, 1));
        (oneWaitingAgain[tenant.Path].IsWaiting, oneWaitingAgain[tenant.Path].IsWorking).ShouldBe((false, true));
        (oneWaitingAgain[shard.Path].IsWaiting, oneWaitingAgain[shard.Path].IsWorking).ShouldBe((false, true));
        result.Snapshot.Counts.Waiting.ShouldBe(0);
        result.Snapshot[shard.Path].Counts.Waiting.ShouldBe(0);
        (result.Snapshot[shard.Path].IsWaiting, result.Snapshot[shard.Path].IsWorking).ShouldBe((false, false));
        (result.Snapshot[tenant.Path].IsWaiting, result.Snapshot[tenant.Path].IsWorking).ShouldBe((false, false));
        reporter.Events.OfType<GroupSettled>().ShouldAllBe(group => group.Counts.Waiting == 0);
    }

    /// <summary>Everything a node shows that a task's reports can change, as one line, so two reads of it can be compared by value.</summary>
    private static string Shown(NodeSnapshot node)
        => $"{node.Status} {node.Settled:O} '{node.StatusText}' {node.Count}/{node.Total} '{node.Message}' {node.Failure} "
            + $"warnings {string.Join("|", node.Warnings)} +{node.WarningsOmitted} detail {string.Join("|", node.Detail)} +{node.DetailOmitted} "
            + $"waiting {node.WaitingSince:O} '{node.WaitingText}'";
}
