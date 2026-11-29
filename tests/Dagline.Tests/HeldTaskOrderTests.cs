using Dagline.Testing;
using Dagline.TestSupport;

namespace Dagline.Tests;

/// <summary>
/// Which held tasks start, and when, as a full limit gives slots back: in declaration order, and a held task that does not fit
/// never holds up those behind it.
/// </summary>
public class HeldTaskOrderTests
{
    [Test]
    public void A_held_task_still_held_by_a_second_full_limit_does_not_hold_up_a_task_behind_it()
    {
        var firstLoad = new PausedBody();
        var export = new PausedBody();
        var secondLoad = new PausedBody();
        var builder = new GraphBuilder();
        builder.Task("load-1", firstLoad.Body).Limit("database");
        builder.Task("export", export.Body).Limit("files");
        var merge = builder.Task("merge", _ => Task.CompletedTask).Limit("database").Limit("files");
        builder.Task("load-2", secondLoad.Body).Limit("database");
        var reporter = new RecordingReporter();

        var run = ScriptedRun.Start(
            builder.Build(),
            new RunOptions
            {
                Journal = Journal.None,
                Limits = new Dictionary<string, int> { ["database"] = 1, ["files"] = 1 },
                Reporters = [reporter],
            });
        run.Pump();
        (firstLoad.Started.IsCompleted, export.Started.IsCompleted, secondLoad.Started.IsCompleted).ShouldBe((true, true, false));

        // When load-1 gives database back, merge is tried first and turned away by files, and load-2 starts in the same walk.
        firstLoad.Release();
        run.Pump();
        secondLoad.Started.IsCompleted.ShouldBeTrue();
        run.Run.Current[merge.Path].Status.ShouldBe(NodeStatus.Ready);

        // Export gives files back, but load-2 still holds database, so merge waits for both.
        export.Release();
        run.Pump();
        run.Run.Current[merge.Path].Status.ShouldBe(NodeStatus.Ready);
        secondLoad.Release();
        run.Pump();
        run.Run.Current[merge.Path].Status.ShouldBe(NodeStatus.Succeeded);
        var result = run.Finish(TimeSpan.Zero);

        result.Outcome.ShouldBe(RunOutcome.Complete);
    }

    [Test]
    public void Held_tasks_not_reached_once_the_max_running_tasks_is_reached_start_when_a_task_holding_no_limit_settles()
    {
        var firstLoad = new PausedBody();
        var secondLoad = new PausedBody();
        var firstReport = new PausedBody();
        var secondReport = new PausedBody();
        var thirdLoad = new PausedBody();
        var builder = new GraphBuilder();
        var load = builder.Task("load-1", firstLoad.Body).Limit("database");
        builder.Task("load-2", secondLoad.Body).Limit("database");
        builder.Task("report-1", firstReport.Body).Requires(load);
        builder.Task("report-2", secondReport.Body).Requires(load);
        builder.Task("load-3", thirdLoad.Body).Limit("database");
        builder.Task("load-4", _ => Task.CompletedTask).Limit("database");
        var reporter = new RecordingReporter();

        var run = ScriptedRun.Start(
            builder.Build(),
            new RunOptions
            {
                Journal = Journal.None,
                MaxRunningTasks = 3,
                Limits = new Dictionary<string, int> { ["database"] = 2 },
                Reporters = [reporter],
            });
        run.Pump();
        (firstLoad.Started.IsCompleted, secondLoad.Started.IsCompleted, thirdLoad.Started.IsCompleted).ShouldBe((true, true, false));

        // load-1 gives database back, and report-1 and report-2, declared before load-3, take the last two running slots.
        firstLoad.Release();
        run.Pump();
        (firstReport.Started.IsCompleted, secondReport.Started.IsCompleted, thirdLoad.Started.IsCompleted).ShouldBe((true, true, false));

        // report-1 holds no limit, so it gives no slot of database back, but load-3 was never reached and still fits.
        firstReport.Release();
        run.Pump();
        thirdLoad.Started.IsCompleted.ShouldBeTrue();
        secondLoad.Release();
        secondReport.Release();
        thirdLoad.Release();
        var result = run.Finish(TimeSpan.Zero);

        result.Outcome.ShouldBe(RunOutcome.Complete);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task A_limit_named_on_a_group_holds_back_the_tasks_beneath_it_as_one_named_on_each_task_does(bool namedOnTheGroup)
    {
        // Every body is paused and the test releases one at a time, so each start asserted on can happen at one
        // point only.
        var holder = new PausedBody();
        var firstLoad = new PausedBody();
        var secondLoad = new PausedBody();
        var publish = new PausedBody();
        var builder = new GraphBuilder();
        builder.Task("holder", holder.Body).Limit("database");
        var shard = builder.Group("shard-1");
        var loads = new[] { shard.Task("load-1", firstLoad.Body), shard.Task("load-2", secondLoad.Body) };
        if (namedOnTheGroup)
        {
            shard.Limit("database");
        }
        else
        {
            foreach (var task in loads)
            {
                task.Limit("database");
            }
        }

        builder.Task("publish", publish.Body);
        var reporter = new RecordingReporter();

        var run = Runner.RunAsync(
            builder.Build(),
            new RunOptions
            {
                Journal = Journal.None,
                Limits = new Dictionary<string, int> { ["database"] = 1 },
                Reporters = [reporter],
            });
        await holder.Started;
        await publish.Started;
        holder.Release();
        await firstLoad.Started;
        firstLoad.Release();
        await secondLoad.Started;
        secondLoad.Release();
        publish.Release();
        var result = await run;

        // The loads are held behind holder while publish, declared after them, starts in the first walk.
        result.Outcome.ShouldBe(RunOutcome.Complete);
        var lines = reporter.Lines.ToList();
        lines.IndexOf("publish: ready -> running").ShouldBeLessThan(lines.IndexOf("holder: running -> succeeded"));
        lines.IndexOf("shard-1/load-1: ready -> running").ShouldBeGreaterThan(lines.IndexOf("holder: running -> succeeded"));
        lines.IndexOf("shard-1/load-2: ready -> running").ShouldBeGreaterThan(lines.IndexOf("shard-1/load-1: running -> succeeded"));
        lines.IndexOf("shard-1/load-2: ready -> running").ShouldBeLessThan(lines.IndexOf("publish: running -> succeeded"));
        reporter.Snapshots.Max(snapshot => snapshot.Limits["database"].InUse).ShouldBe(1);
    }
}
