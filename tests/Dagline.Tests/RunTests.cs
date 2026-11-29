using Dagline.TestSupport;

namespace Dagline.Tests;

public class RunTests
{
    [Test]
    public async Task A_task_that_requires_several_tasks_becomes_ready_only_once_all_of_them_have_succeeded()
    {
        var builder = new GraphBuilder();
        var first = builder.Task("shard-1", _ => Task.CompletedTask);
        var second = builder.Task("shard-2", _ => Task.CompletedTask);
        builder.Task("merge", _ => Task.CompletedTask).Requires(first).Requires(second);
        var reporter = new RecordingReporter();

        var result = await Runner.RunAsync(
            builder.Build(),
            new RunOptions { Journal = Journal.None, Reporters = [reporter] });

        result.Outcome.ShouldBe(RunOutcome.Complete);
        var lines = reporter.Lines.ToList();
        var mergeReady = lines.IndexOf("merge: pending -> ready");
        mergeReady.ShouldBeGreaterThan(lines.IndexOf("shard-1: running -> succeeded"));
        mergeReady.ShouldBeGreaterThan(lines.IndexOf("shard-2: running -> succeeded"));
        lines.Skip(mergeReady).ShouldBe(
        [
            "merge: pending -> ready",
            "merge: ready -> running",
            "merge: running -> succeeded",
            "run ended: complete",
        ]);
    }

    [Test]
    public async Task A_graph_with_no_tasks_is_complete_and_publishes_only_the_start_and_the_end()
    {
        var reporter = new RecordingReporter();

        var result = await Runner.RunAsync(
            new GraphBuilder().Build(),
            new RunOptions { Journal = Journal.None, Reporters = [reporter] });

        result.Outcome.ShouldBe(RunOutcome.Complete);
        reporter.Lines.ShouldBe(["run started", "run ended: complete"]);
    }

    [Test]
    public async Task One_built_graph_can_be_run_twice()
    {
        var bodiesRun = 0;
        var builder = new GraphBuilder();
        var prepare = builder.Task("prepare", _ => CountBody());
        builder.Task("publish", _ => CountBody()).Requires(prepare);
        var graph = builder.Build();
        var first = new RecordingReporter();
        var second = new RecordingReporter();

        var firstResult = await Runner.RunAsync(graph, new RunOptions { Journal = Journal.None, Reporters = [first] });
        var secondResult = await Runner.RunAsync(graph, new RunOptions { Journal = Journal.None, Reporters = [second] });

        firstResult.Outcome.ShouldBe(RunOutcome.Complete);
        secondResult.Outcome.ShouldBe(RunOutcome.Complete);
        bodiesRun.ShouldBe(4);
        second.Lines.ShouldBe(first.Lines);
        second.Lines.ShouldBe(
        [
            "run started",
            "prepare: pending -> ready",
            "prepare: ready -> running",
            "prepare: running -> succeeded",
            "publish: pending -> ready",
            "publish: ready -> running",
            "publish: running -> succeeded",
            "run ended: complete",
        ]);

        Task CountBody()
        {
            Interlocked.Increment(ref bodiesRun);
            return Task.CompletedTask;
        }
    }

    [Test]
    public async Task A_started_run_answers_its_current_snapshot_at_once_and_its_result_is_what_running_it_in_one_call_gives()
    {
        var builder = new GraphBuilder();
        var prepare = new PausedBody();
        var prepareTask = builder.Task("prepare", prepare.Body);
        builder.Task("publish", _ => Task.CompletedTask).Requires(prepareTask);

        var run = Runner.Start(builder.Build(), new RunOptions { Journal = Journal.None });
        var atTheStart = run.Current;
        await prepare.Started;
        prepare.Release();
        var result = await run.Result;

        atTheStart.Nodes.Count.ShouldBe(2);
        atTheStart.Ended.ShouldBeNull();
        run.Result.ShouldBeSameAs(run.Result);
        result.Outcome.ShouldBe(RunOutcome.Complete);
        run.Current.ShouldBeSameAs(result.Snapshot);
    }

    [Test]
    public async Task A_reporter_is_handed_a_source_of_snapshots_that_is_not_the_run()
    {
        var builder = new GraphBuilder();
        builder.Task("prepare", _ => Task.CompletedTask);
        var reporter = new RecordingReporter();

        var run = Runner.Start(builder.Build(), new RunOptions { Journal = Journal.None, Reporters = [reporter] });
        var result = await run.Result;
        var source = await reporter.Source;

        source.ShouldNotBeAssignableTo<Run>();
        source.Current.ShouldBeSameAs(result.Snapshot);
    }
}
