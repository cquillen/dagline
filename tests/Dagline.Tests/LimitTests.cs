using Dagline.TestSupport;

namespace Dagline.Tests;

public class LimitTests
{
    [Test]
    public async Task The_number_of_running_tasks_that_hold_a_limit_never_exceeds_its_size()
    {
        const int size = 2;
        var loads = Enumerable.Range(0, 10).Select(_ => new PausedBody()).ToList();
        var builder = new GraphBuilder();
        for (var shard = 1; shard <= 10; shard++)
        {
            builder.Task($"load-{shard}", loads[shard - 1].Body).Limit("database");
            builder.Task($"verify-{shard}", async _ => await Task.Yield());
        }

        var reporter = new RecordingReporter();
        var run = ScriptedDriver.Start(
            builder.Build(),
            new RunOptions
            {
                Journal = Journal.None,
                Limits = new Dictionary<string, int> { ["database"] = size },
                Reporters = [reporter],
            });
        run.Pump();

        // Each load ends in turn, in declaration order, and each end lets exactly the next load start.
        for (var ended = 0; ended < loads.Count; ended++)
        {
            var holding = Math.Min(size, loads.Count - ended);
            loads.Select(load => load.Started.IsCompleted).ShouldBe(
                Enumerable.Range(0, loads.Count).Select(index => index < ended + holding));
            (RunningHoldersOfDatabase(run.Current), run.Current.Limits["database"].InUse).ShouldBe((holding, holding));
            loads[ended].Release();
            run.Pump();
        }

        var result = await run.Finish();

        result.Outcome.ShouldBe(RunOutcome.Complete);
        reporter.Snapshots.Max(RunningHoldersOfDatabase).ShouldBe(size);
        reporter.Snapshots.Max(snapshot => snapshot.Limits["database"].InUse).ShouldBe(size);
    }

    [Test]
    public async Task A_limit_named_on_a_group_applies_to_every_task_beneath_it_at_any_depth()
    {
        const int size = 2;
        var bodies = Enumerable.Range(0, 7).Select(_ => new PausedBody()).ToList();
        var builder = new GraphBuilder();
        var shard = builder.Group("shard-1");
        shard.Task("prepare", bodies[0].Body);
        var next = 1;
        foreach (var tenant in new[] { "tenant-a", "tenant-b", "tenant-c" })
        {
            var tenantGroup = shard.Group(tenant);
            tenantGroup.Task("load", bodies[next++].Body);
            tenantGroup.Group("batch-1").Task("verify", bodies[next++].Body);
        }

        // The limit covers the tasks added before it was named as well.
        shard.Limit("database");
        var reporter = new RecordingReporter();
        var run = ScriptedDriver.Start(
            builder.Build(),
            new RunOptions
            {
                Journal = Journal.None,
                Limits = new Dictionary<string, int> { ["database"] = size },
                Reporters = [reporter],
            });
        run.Pump();

        // Each body ends in turn, in declaration order, and each end lets exactly the next task beneath the group start.
        for (var ended = 0; ended < bodies.Count; ended++)
        {
            var holding = Math.Min(size, bodies.Count - ended);
            bodies.Select(body => body.Started.IsCompleted).ShouldBe(
                Enumerable.Range(0, bodies.Count).Select(index => index < ended + holding));
            run.Current.Limits["database"].InUse.ShouldBe(holding);
            bodies[ended].Release();
            run.Pump();
        }

        var result = await run.Finish();

        result.Outcome.ShouldBe(RunOutcome.Complete);

        // Every task of this graph is beneath the group, so every running task holds the limit.
        reporter.Snapshots.Max(snapshot => snapshot.Counts[NodeStatus.Running]).ShouldBe(size);
        reporter.Snapshots.Max(snapshot => snapshot.Limits["database"].InUse).ShouldBe(size);
    }

    [Test]
    [Arguments("network")]
    [Arguments("database")]
    [Arguments("files")]
    public async Task A_task_holds_its_own_limits_and_those_of_every_group_that_holds_it(string fullLimit)
    {
        // Not repeated: the two tasks share a limit of size 1, so one body runs at a time and the events can come in one order only.
        var builder = new GraphBuilder();
        builder.Task("holder", _ => Task.CompletedTask).Limit(fullLimit);
        builder.Group("shard-1").Limit("network")
            .Group("tenant-a").Limit("database")
            .Task("load", _ => Task.CompletedTask).Limit("files");
        var reporter = new RecordingReporter();

        var result = await Runner.RunAsync(
            builder.Build(),
            new RunOptions
            {
                Journal = Journal.None,
                Limits = new Dictionary<string, int> { ["network"] = 1, ["database"] = 1, ["files"] = 1 },
                Reporters = [reporter],
            });

        // Whichever of its three limits the other task fills, the nested task is passed over until that task settles.
        result.Outcome.ShouldBe(RunOutcome.Complete);
        reporter.Lines.Where(line => !line.StartsWith("group ", StringComparison.Ordinal)).ShouldBe(
        [
            "run started",
            "holder: pending -> ready",
            "shard-1/tenant-a/load: pending -> ready",
            "holder: ready -> running",
            "holder: running -> succeeded",
            "shard-1/tenant-a/load: ready -> running",
            "shard-1/tenant-a/load: running -> succeeded",
            "run ended: complete",
        ]);
    }

    [Test]
    public async Task A_task_that_needs_two_limits_holds_neither_while_one_of_them_is_full_when_the_first_is_given_back_first()
    {
        var load = new PausedBody();
        var export = new PausedBody();
        var (graph, merge) = TwoLimits(load, export);
        var reporter = new RecordingReporter();
        var run = ScriptedDriver.Start(graph, TwoLimitsOptions(reporter));
        run.Pump();

        load.Release();
        run.Pump();
        var filesFull = run.Current;
        export.Release();
        var result = await run.Finish();

        // Had merge taken its slot of files while it waited for database, export could not have started in the first step.
        result.Outcome.ShouldBe(RunOutcome.Complete);
        filesFull[merge.Path].Status.ShouldBe(NodeStatus.Ready);
        (filesFull.Limits["database"].InUse, filesFull.Limits["files"].InUse).ShouldBe((0, 1));
        reporter.Lines.ShouldBe(
        [
            "run started",
            "load: pending -> ready",
            "merge: pending -> ready",
            "export: pending -> ready",
            "load: ready -> running",
            "export: ready -> running",
            "load: running -> succeeded",
            "export: running -> succeeded",
            "merge: ready -> running",
            "merge: running -> succeeded",
            "run ended: complete",
        ]);
    }

    [Test]
    public async Task A_task_that_needs_two_limits_holds_neither_while_one_of_them_is_full_when_the_second_is_given_back_first()
    {
        var load = new PausedBody();
        var export = new PausedBody();
        var (graph, merge) = TwoLimits(load, export);
        var reporter = new RecordingReporter();
        var run = ScriptedDriver.Start(graph, TwoLimitsOptions(reporter));
        run.Pump();

        export.Release();
        run.Pump();
        var databaseFull = run.Current;
        load.Release();
        var result = await run.Finish();

        // Had merge taken its slot of database while it waited for files, load could not have started in the first step.
        result.Outcome.ShouldBe(RunOutcome.Complete);
        databaseFull[merge.Path].Status.ShouldBe(NodeStatus.Ready);
        (databaseFull.Limits["database"].InUse, databaseFull.Limits["files"].InUse).ShouldBe((1, 0));
        reporter.Lines.ShouldBe(
        [
            "run started",
            "load: pending -> ready",
            "merge: pending -> ready",
            "export: pending -> ready",
            "load: ready -> running",
            "export: ready -> running",
            "export: running -> succeeded",
            "load: running -> succeeded",
            "merge: ready -> running",
            "merge: running -> succeeded",
            "run ended: complete",
        ]);
    }

    [Test]
    public async Task A_ready_task_whose_limit_is_full_is_passed_over_and_a_task_behind_it_starts()
    {
        // Not repeated: every body is paused and the test releases one at a time, so the events asserted can come in one order only.
        var firstLoad = new PausedBody();
        var secondLoad = new PausedBody();
        var publish = new PausedBody();
        var builder = new GraphBuilder();
        builder.Task("load-1", firstLoad.Body).Limit("database");
        var held = builder.Task("load-2", secondLoad.Body).Limit("database");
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
        var source = await reporter.Source;
        await firstLoad.Started;
        await publish.Started;
        var limitFull = source.Current;
        firstLoad.Release();
        await secondLoad.Started;
        secondLoad.Release();
        publish.Release();
        var result = await run;

        result.Outcome.ShouldBe(RunOutcome.Complete);
        limitFull[held.Path].Status.ShouldBe(NodeStatus.Ready);
        reporter.Lines.Take(8).ShouldBe(
        [
            "run started",
            "load-1: pending -> ready",
            "load-2: pending -> ready",
            "publish: pending -> ready",
            "load-1: ready -> running",
            "publish: ready -> running",
            "load-1: running -> succeeded",
            "load-2: ready -> running",
        ]);
    }

    private static (Graph Graph, TaskNode Merge) TwoLimits(PausedBody load, PausedBody export)
    {
        var builder = new GraphBuilder();
        builder.Task("load", load.Body).Limit("database");
        var merge = builder.Task("merge", _ => Task.CompletedTask).Limit("database").Limit("files");
        builder.Task("export", export.Body).Limit("files");
        return (builder.Build(), merge);
    }

    private static RunOptions TwoLimitsOptions(RecordingReporter reporter) => new()
    {
        Journal = Journal.None,
        Limits = new Dictionary<string, int> { ["database"] = 1, ["files"] = 1 },
        Reporters = [reporter],
    };

    private static int RunningHoldersOfDatabase(Snapshot snapshot)
        => snapshot.Nodes.Count(node => node.Limits.Contains("database") && node.Status is NodeStatus.Running);
}
