using Dagline.TestSupport;

namespace Dagline.Tests;

public class MaxRunningTasksTests
{
    [Test]
    public async Task The_number_of_task_bodies_running_at_once_never_exceeds_the_max_running_tasks()
    {
        const int maxRunningTasks = 3;
        var bodies = Enumerable.Range(0, 20).Select(_ => new PausedBody()).ToList();
        var builder = new GraphBuilder();
        for (var shard = 1; shard <= 20; shard++)
        {
            builder.Task($"shard-{shard}", bodies[shard - 1].Body);
        }

        var reporter = new RecordingReporter();
        var run = ScriptedDriver.Start(builder.Build(), new RunOptions { Journal = Journal.None, MaxRunningTasks = maxRunningTasks, Reporters = [reporter] });
        run.Pump();

        // Each body ends in turn, in declaration order, and each end lets exactly the next ready task start.
        for (var ended = 0; ended < bodies.Count; ended++)
        {
            var running = Math.Min(maxRunningTasks, bodies.Count - ended);
            bodies.Select(body => body.Started.IsCompleted).ShouldBe(
                Enumerable.Range(0, bodies.Count).Select(index => index < ended + running));
            run.Current.RunningTasks.InUse.ShouldBe(running);
            bodies[ended].Release();
            run.Pump();
        }

        var result = await run.Finish();

        result.Outcome.ShouldBe(RunOutcome.Complete);
        reporter.Snapshots.Max(snapshot => snapshot.Counts[NodeStatus.Running]).ShouldBe(maxRunningTasks);
        reporter.Snapshots.Max(snapshot => snapshot.RunningTasks.InUse).ShouldBe(maxRunningTasks);
    }

    [Test]
    public async Task Whenever_a_task_settles_the_next_ready_task_in_declaration_order_starts()
    {
        // Not repeated: every body is paused and the test releases one at a time, so the events asserted can come in one order only.
        var bodies = Enumerable.Range(0, 4).Select(_ => new PausedBody()).ToList();
        var builder = new GraphBuilder();
        builder.Task("shard-1", bodies[0].Body);
        builder.Task("shard-2", bodies[1].Body);
        builder.Task("shard-3", bodies[2].Body);
        builder.Task("shard-4", bodies[3].Body);
        var reporter = new RecordingReporter();

        var run = Runner.RunAsync(builder.Build(), new RunOptions { Journal = Journal.None, MaxRunningTasks = 2, Reporters = [reporter] });
        await bodies[0].Started;
        await bodies[1].Started;
        bodies[1].Release();
        await bodies[2].Started;
        bodies[0].Release();
        await bodies[3].Started;
        bodies[2].Release();
        bodies[3].Release();
        var result = await run;

        result.Outcome.ShouldBe(RunOutcome.Complete);
        reporter.Lines.Take(11).ShouldBe(
        [
            "run started",
            "shard-1: pending -> ready",
            "shard-2: pending -> ready",
            "shard-3: pending -> ready",
            "shard-4: pending -> ready",
            "shard-1: ready -> running",
            "shard-2: ready -> running",
            "shard-2: running -> succeeded",
            "shard-3: ready -> running",
            "shard-1: running -> succeeded",
            "shard-4: ready -> running",
        ]);
    }

    [Test]
    public async Task A_task_that_has_just_become_ready_starts_before_a_held_task_later_in_declaration_order()
    {
        // Not repeated: a max running tasks of 1 lets one body run at a time, so the events can come in one order only.
        var builder = new GraphBuilder();
        var prepare = builder.Task("prepare", _ => Task.CompletedTask);
        builder.Task("publish", _ => Task.CompletedTask).Requires(prepare);
        builder.Task("export", _ => Task.CompletedTask);
        var reporter = new RecordingReporter();

        var result = await Runner.RunAsync(
            builder.Build(),
            new RunOptions { Journal = Journal.None, MaxRunningTasks = 1, Reporters = [reporter] });

        // Declaration order decides, not how long a task has been ready: there is no fairness.
        result.Outcome.ShouldBe(RunOutcome.Complete);
        reporter.Lines.ShouldBe(
        [
            "run started",
            "prepare: pending -> ready",
            "export: pending -> ready",
            "prepare: ready -> running",
            "prepare: running -> succeeded",
            "publish: pending -> ready",
            "publish: ready -> running",
            "publish: running -> succeeded",
            "export: ready -> running",
            "export: running -> succeeded",
            "run ended: complete",
        ]);
    }

    [Test]
    public async Task With_a_max_running_tasks_of_one_the_ready_tasks_run_one_at_a_time_in_declaration_order()
    {
        // Not repeated: a max running tasks of 1 lets one body run at a time, so the events can come in one order only.
        var builder = new GraphBuilder();
        builder.Task("shard-1", _ => Task.CompletedTask);
        builder.Task("shard-2", _ => Task.CompletedTask);
        builder.Task("shard-3", _ => Task.CompletedTask);
        var reporter = new RecordingReporter();

        var result = await Runner.RunAsync(
            builder.Build(),
            new RunOptions { Journal = Journal.None, MaxRunningTasks = 1, Reporters = [reporter] });

        result.Outcome.ShouldBe(RunOutcome.Complete);
        reporter.Lines.ShouldBe(
        [
            "run started",
            "shard-1: pending -> ready",
            "shard-2: pending -> ready",
            "shard-3: pending -> ready",
            "shard-1: ready -> running",
            "shard-1: running -> succeeded",
            "shard-2: ready -> running",
            "shard-2: running -> succeeded",
            "shard-3: ready -> running",
            "shard-3: running -> succeeded",
            "run ended: complete",
        ]);
    }
}
