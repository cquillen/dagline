using Dagline.Testing;
using Dagline.TestSupport;
using Microsoft.Extensions.Time.Testing;

namespace Dagline.Tests;

public class WaitingTests
{
    private static readonly DateTimeOffset _runStart = new(2026, 11, 11, 4, 12, 0, TimeSpan.Zero);

    [Test]
    public void Opening_a_scope_begins_the_wait_and_closing_it_ends_the_wait_with_the_same_text_and_start_time()
    {
        var clock = new FakeTimeProvider(_runStart);
        var trigger = new PausedBody();
        var poll = new PausedBody();
        var builder = new GraphBuilder();
        builder.Task("job", async context =>
        {
            await trigger.Body(context);
            using (context.BeginWaiting("job 17 to finish"))
            {
                await poll.Body(context);
            }
        });
        var reporter = new RecordingReporter();

        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None, TimeProvider = clock, Reporters = [reporter] });
        run.Pump();
        clock.Advance(TimeSpan.FromSeconds(2));
        trigger.Release();
        run.Pump();
        clock.Advance(TimeSpan.FromSeconds(98));
        poll.Release();
        run.Finish(TimeSpan.Zero);

        var waitBegan = _runStart.AddSeconds(2);
        var waitEnded = _runStart.AddSeconds(100);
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
        var waits = reporter.Events.OfType<WaitingChanged>().ToList();
        WaitFacts(waits[0]).ShouldBe((waitBegan, NodePath.Parse("job"), Waiting: true, "job 17 to finish", Since: waitBegan));
        WaitFacts(waits[1]).ShouldBe((waitEnded, NodePath.Parse("job"), Waiting: false, "job 17 to finish", Since: waitBegan));
    }

    [Test]
    public void The_node_shows_the_start_time_and_text_while_the_scope_is_open_and_neither_once_it_has_closed()
    {
        var clock = new FakeTimeProvider(_runStart);
        var poll = new PausedBody();
        var tidy = new PausedBody();
        var builder = new GraphBuilder();
        var jobTask = builder.Task("job", async context =>
        {
            using (context.BeginWaiting("job 17 to finish"))
            {
                await poll.Body(context);
            }

            await tidy.Body(context);
        });
        var reporter = new RecordingReporter();

        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None, TimeProvider = clock, Reporters = [reporter] });
        run.Pump();
        var waiting = run.Run.Current[jobTask.Path];
        clock.Advance(TimeSpan.FromSeconds(30));
        poll.Release();
        run.Pump();
        var working = run.Run.Current[jobTask.Path];
        tidy.Release();
        run.Finish(TimeSpan.Zero);

        waiting.WaitingSince.ShouldBe(_runStart);
        waiting.WaitingText.ShouldBe("job 17 to finish");
        working.WaitingSince.ShouldBeNull();
        working.WaitingText.ShouldBeNull();
        var began = reporter.Events.OfType<WaitingChanged>().First();
        reporter.Snapshots[reporter.Events.ToList().IndexOf(began)][jobTask.Path].WaitingSince.ShouldBe(_runStart);
    }

    [Test]
    public async Task Two_waits_one_after_the_other_give_two_pairs_of_events()
    {
        var builder = new GraphBuilder();
        builder.Task("job", context =>
        {
            using (context.BeginWaiting("job 17 to finish"))
            {
            }

            using (context.BeginWaiting())
            {
            }

            return Task.CompletedTask;
        });
        var reporter = new RecordingReporter();

        await Runner.RunAsync(builder.Build(), new RunOptions { Journal = Journal.None, Reporters = [reporter] });

        reporter.Lines.ShouldBe(
        [
            "run started",
            "job: pending -> ready",
            "job: ready -> running",
            "waiting job: job 17 to finish",
            "waited job",
            "waiting job",
            "waited job",
            "job: running -> succeeded",
            "run ended: complete",
        ]);
    }

    [Test]
    public void A_waiting_task_keeps_its_slots_so_a_second_task_that_holds_the_limit_stays_ready()
    {
        var poll = new PausedBody();
        var builder = new GraphBuilder();
        builder.Task("job", async context =>
        {
            using (context.BeginWaiting("job 17 to finish"))
            {
                await poll.Body(context);
            }
        }).Limit("external");
        var otherTask = builder.Task("other", _ => Task.CompletedTask).Limit("external");
        var reporter = new RecordingReporter();

        var run = ScriptedRun.Start(
            builder.Build(),
            new RunOptions { Journal = Journal.None, Reporters = [reporter], Limits = new Dictionary<string, int> { ["external"] = 1 } });
        run.Pump();
        var waiting = reporter.Events[0].ShouldBeOfType<RunStarted>().Source.Current;
        poll.Release();
        run.Pump();
        run.Finish(TimeSpan.Zero);

        waiting[otherTask.Path].Status.ShouldBe(NodeStatus.Ready);
        (waiting.Limits["external"].Size, waiting.Limits["external"].InUse).ShouldBe((1, 1));
        reporter.Lines.ShouldBe(
        [
            "run started",
            "job: pending -> ready",
            "other: pending -> ready",
            "job: ready -> running",
            "waiting job: job 17 to finish",
            "waited job",
            "job: running -> succeeded",
            "other: ready -> running",
            "other: running -> succeeded",
            "run ended: complete",
        ]);
    }

    [Test]
    public async Task A_scope_opened_after_the_task_has_settled_does_nothing()
    {
        TaskContext? kept = null;
        var builder = new GraphBuilder();
        var jobTask = builder.Task("job", context =>
        {
            kept = context;
            return Task.CompletedTask;
        });
        var reporter = new RecordingReporter();

        var result = await Runner.RunAsync(builder.Build(), new RunOptions { Journal = Journal.None, Reporters = [reporter] });
        var late = kept!.BeginWaiting("job 17 to finish");
        late.Dispose();
        late.Dispose();

        late.ShouldNotBeNull();
        reporter.Events.OfType<WaitingChanged>().ShouldBeEmpty();
        result.Snapshot[jobTask.Path].WaitingSince.ShouldBeNull();
        (await reporter.Source).Current[jobTask.Path].WaitingSince.ShouldBeNull();
    }

    private static (DateTimeOffset At, NodePath Path, bool Waiting, string? Text, DateTimeOffset Since) WaitFacts(WaitingChanged wait)
        => (wait.At, wait.Path, wait.Waiting, wait.Text, wait.Since);
}
