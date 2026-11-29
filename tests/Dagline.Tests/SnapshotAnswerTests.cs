using Dagline.Testing;
using Dagline.TestSupport;
using Microsoft.Extensions.Time.Testing;

namespace Dagline.Tests;

public class SnapshotAnswerTests
{
    private static readonly DateTimeOffset _runStart = new(2026, 11, 11, 4, 12, 0, TimeSpan.Zero);

    [Test]
    public async Task A_run_mid_flight_answers_warnings_time_ran_waiting_working_and_what_a_failure_blocked()
    {
        using var temporary = new TemporaryDirectory();
        var clock = new FakeTimeProvider(_runStart);
        var earlierGraph = new GraphBuilder();
        earlierGraph.Task("earlier", _ => Task.CompletedTask);
        var first = await Runner.RunAsync(earlierGraph.Build(), new RunOptions { Journal = QuickJournal.New(temporary.Path), TimeProvider = clock });

        var checking = new PausedBody();
        var noisyWork = new PausedBody();
        var quietWork = new PausedBody();
        var firstPoll = new PausedBody();
        var secondPoll = new PausedBody();
        var builder = new GraphBuilder();
        var earlier = builder.Task("earlier", _ => Task.CompletedTask);
        var check = builder.Task("check", async context =>
        {
            await checking.Body(context);
            throw context.Fail("bad data");
        });
        var load = builder.Task("load", _ => Task.CompletedTask).Requires(check);
        var publish = builder.Task("publish", _ => Task.CompletedTask).Requires(load);
        var pollA = builder.Task("poll-a", async context =>
        {
            using (context.BeginWaiting("job 17 to finish"))
            {
                await firstPoll.Body(context);
            }
        }).After(check);
        var noisy = builder.Task("noisy", async context =>
        {
            for (var entity = 1; entity <= 102; entity++)
            {
                context.AddWarning($"entity {entity} has no region");
            }

            await noisyWork.Body(context);
        }).After(check);
        var quiet = builder.Task("quiet", quietWork.Body).After(check);
        var pollB = builder.Task("poll-b", async context =>
        {
            using (context.BeginWaiting())
            {
                await secondPoll.Body(context);
            }
        }).After(check);

        // Scripted, so that every report the bodies make before they pause has been applied when the test reads the run.
        var run = ScriptedRun.Start(
            builder.Build(),
            new RunOptions { Journal = QuickJournal.Continue(temporary.Path, first.Snapshot.Journal!.Id), TimeProvider = clock });
        run.Pump();
        clock.Advance(TimeSpan.FromSeconds(5));
        checking.Release();
        run.Pump();
        var midway = run.Run.Current;
        clock.Advance(TimeSpan.FromSeconds(7));
        noisyWork.Release();
        quietWork.Release();
        firstPoll.Release();
        secondPoll.Release();
        var result = run.Finish(TimeSpan.Zero);

        midway.Waiting.Select(task => task.Path).ShouldBe([pollA.Path, pollB.Path]);
        midway.Working.Select(task => task.Path).ShouldBe([noisy.Path, quiet.Path]);
        midway[pollA.Path].IsWaiting.ShouldBeTrue();
        midway[pollA.Path].IsWorking.ShouldBeFalse();
        midway[noisy.Path].IsWaiting.ShouldBeFalse();
        midway[noisy.Path].IsWorking.ShouldBeTrue();
        midway[check.Path].IsWorking.ShouldBeFalse();
        midway[earlier.Path].IsWorking.ShouldBeFalse();
        midway[noisy.Path].WarningCount.ShouldBe(102);
        midway[noisy.Path].Warnings.Count.ShouldBe(100);
        midway[quiet.Path].WarningCount.ShouldBe(0);
        midway[check.Path].Ran.ShouldBe(TimeSpan.FromSeconds(5));
        midway[noisy.Path].Ran.ShouldBeNull();
        midway[load.Path].Ran.ShouldBeNull();
        midway[earlier.Path].IsEarlierSuccess.ShouldBeTrue();
        midway[earlier.Path].Ran.ShouldBeNull();
        midway.TryGetBlocked(check.Path, out var blocked).ShouldBeTrue();
        blocked!.Tasks.Select(task => task.Path).ShouldBe([load.Path, publish.Path]);
        midway.TryGetBlocked(noisy.Path, out var none).ShouldBeFalse();
        none.ShouldBeNull();

        var final = result.Snapshot;
        final.Waiting.ShouldBeEmpty();
        final.Working.ShouldBeEmpty();
        final[pollA.Path].IsWaiting.ShouldBeFalse();
        final[noisy.Path].IsWorking.ShouldBeFalse();
        final[noisy.Path].WarningCount.ShouldBe(102);
        final[noisy.Path].Ran.ShouldBe(TimeSpan.FromSeconds(7));
        final[check.Path].Ran.ShouldBe(TimeSpan.FromSeconds(5));
        final[earlier.Path].Ran.ShouldBeNull();
        final.TryGetBlocked(check.Path, out var stillBlocked).ShouldBeTrue();
        stillBlocked.ShouldBe(final.Blocked.Single());
    }

    [Test]
    public async Task A_continuing_run_lists_its_earlier_successes_in_declaration_order()
    {
        using var temporary = new TemporaryDirectory();
        var firstGraph = new GraphBuilder();
        var firstShard = firstGraph.Group("shard-1");
        firstShard.Task("load", _ => Task.CompletedTask);
        firstShard.Task("check", context => throw context.Fail("bad data"));
        firstGraph.Task("export", _ => Task.CompletedTask);
        firstGraph.Task("publish", _ => Task.CompletedTask);
        var first = await Runner.RunAsync(firstGraph.Build(), new RunOptions { Journal = QuickJournal.New(temporary.Path) });

        var builder = new GraphBuilder();
        var shard = builder.Group("shard-1");
        var load = shard.Task("load", _ => Task.CompletedTask);
        var check = shard.Task("check", _ => Task.CompletedTask);
        var export = builder.Task("export", _ => Task.CompletedTask);
        var publish = builder.Task("publish", _ => Task.CompletedTask);
        var fresh = builder.Task("fresh", _ => Task.CompletedTask);
        var reporter = new RecordingReporter();

        var second = await Runner.RunAsync(
            builder.Build(),
            new RunOptions { Journal = QuickJournal.Continue(temporary.Path, first.Snapshot.Journal!.Id), Reporters = [reporter] });

        reporter.Snapshots[0].EarlierSuccesses.Select(task => task.Path).ShouldBe([load.Path, export.Path, publish.Path]);
        second.Snapshot.EarlierSuccesses.Select(task => task.Path).ShouldBe([load.Path, export.Path, publish.Path]);
        second.Snapshot.EarlierSuccesses[0].ShouldBeSameAs(second.Snapshot[load.Path]);
        second.Snapshot.EarlierSuccesses.ShouldNotContain(second.Snapshot[check.Path]);
        second.Snapshot.EarlierSuccesses.ShouldNotContain(second.Snapshot[fresh.Path]);
    }

    [Test]
    public void The_facts_of_a_stop_the_app_asked_for_say_the_app_asked()
    {
        using var stop = new CancellationTokenSource();
        var builder = new GraphBuilder();
        builder.Task("load", async context =>
        {
            // Cancel, not CancelAsync: its callbacks, the run's among them, run here on the pump and not on the thread pool.
            stop.Cancel();
            await Task.Delay(Timeout.InfiniteTimeSpan, context.CancellationToken);
        });
        var reporter = new RecordingReporter();

        var result = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None, Reporters = [reporter] }, stop.Token).Finish(TimeSpan.Zero);

        var requested = reporter.Events.ToList().FindIndex(runEvent => runEvent is StopRequested);
        reporter.Snapshots[requested].Stop!.By.ShouldBe(StopRequester.App);
        result.Snapshot.Stop!.By.ShouldBe(StopRequester.App);
    }

    [Test]
    public void Empty_text_a_task_reports_is_none_and_waiting_text_is_one_line()
    {
        var brokenWait = new PausedBody();
        var blankWait = new PausedBody();
        var builder = new GraphBuilder();
        var quiet = builder.Task("quiet", context =>
        {
            context.SetMessage("");
            return Task.CompletedTask;
        });
        var retracted = builder.Task("retracted", context =>
        {
            context.SetMessage("loaded 40 entities");
            context.SetMessage("");
            return Task.CompletedTask;
        });
        var rejected = builder.Task("rejected", context => throw context.Fail(""));
        var broken = builder.Task("broken", async context =>
        {
            using (context.BeginWaiting("job 2\r\nqueued\nbehind job 1"))
            {
                await brokenWait.Body(context);
            }
        });
        var blank = builder.Task("blank", async context =>
        {
            using (context.BeginWaiting(""))
            {
                await blankWait.Body(context);
            }
        });
        var reporter = new RecordingReporter();

        // Scripted, so that both waits have been applied when the test reads the run.
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None, Reporters = [reporter] });
        run.Pump();
        var waiting = run.Run.Current;
        brokenWait.Release();
        blankWait.Release();
        var result = run.Finish(TimeSpan.Zero);

        result.Snapshot[quiet.Path].Message.ShouldBeNull();
        result.Snapshot[retracted.Path].Message.ShouldBeNull();
        result.Snapshot[rejected.Path].Failure.ShouldBe(FailureKind.Reported);
        result.Snapshot[rejected.Path].Message.ShouldBeNull();
        waiting[broken.Path].WaitingText.ShouldBe("job 2 queued behind job 1");
        waiting[blank.Path].WaitingSince.ShouldNotBeNull();
        waiting[blank.Path].WaitingText.ShouldBeNull();
        var waits = reporter.Events.OfType<WaitingChanged>().ToList();
        waits.Where(wait => wait.Path == broken.Path).Select(wait => wait.Text).ShouldBe(["job 2 queued behind job 1", "job 2 queued behind job 1"]);
        waits.Where(wait => wait.Path == blank.Path).Select(wait => wait.Text).ShouldBe([null, null]);
    }

    [Test]
    public void What_a_later_run_has_left_counts_every_task_not_succeeded_on_a_journal_and_none_with_no_journal()
    {
        using var temporary = new TemporaryDirectory();
        var onAJournal = LeftForALaterRun(QuickJournal.New(temporary.Path));
        var withNoJournal = LeftForALaterRun(Journal.None);

        onAJournal.ShouldBe((MidRun: 3, AtTheEnd: 2, Unsucceeded: 2));
        withNoJournal.ShouldBe((MidRun: 0, AtTheEnd: 0, Unsucceeded: 2));
    }

    [Test]
    public void The_earlier_successes_carry_every_warning_of_the_run_they_succeeded_in_those_kept_and_those_only_counted()
    {
        using var temporary = new TemporaryDirectory();
        var first = ScriptedRun.Start(WarningGraph(_ => throw new InvalidOperationException("bad data")), new RunOptions { Journal = QuickJournal.New(temporary.Path) })
            .Finish(TimeSpan.Zero);
        var withNoJournal = ScriptedRun.Start(WarningGraph(ChecksTwice), new RunOptions { Journal = Journal.None }).Finish(TimeSpan.Zero);

        var continued = ScriptedRun.Start(
            WarningGraph(ChecksTwice),
            new RunOptions { Journal = QuickJournal.Continue(temporary.Path, first.Snapshot.Journal!.Id) }).Finish(TimeSpan.Zero);

        first.Snapshot.EarlierSuccessesWarningCount.ShouldBe(0);
        withNoJournal.Snapshot.EarlierSuccessesWarningCount.ShouldBe(0);
        continued.Snapshot.EarlierSuccessesWithWarnings.Sum(task => task.Warnings.Count).ShouldBe(101);
        continued.Snapshot.EarlierSuccessesWarningCount.ShouldBe(103);
        continued.Snapshot.WarningCount.ShouldBe(104);
    }

    /// <summary>
    /// One run of a task that succeeds, one that fails and one it blocks, with a journal or none: how many tasks a later run has
    /// left while the first is still running, and at the end, beside how many have not succeeded at the end.
    /// </summary>
    private static (int MidRun, int AtTheEnd, int Unsucceeded) LeftForALaterRun(Journal journal)
    {
        var load = new PausedBody();
        var builder = new GraphBuilder();
        builder.Task("load", load.Body);
        var check = builder.Task("check", _ => throw new InvalidOperationException("bad data"));
        builder.Task("publish", _ => Task.CompletedTask).Requires(check);
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = journal });
        run.Pump();
        var midRun = run.Run.Current.LeftForALaterRun;

        load.Release();
        var result = run.Finish(TimeSpan.Zero);

        return (midRun, result.Snapshot.LeftForALaterRun, result.Snapshot.Counts.Unsucceeded);
    }

    /// <summary>
    /// A task that adds 102 warnings, 100 of them kept, and one that adds one, both succeeding, beside a task with the body
    /// <paramref name="check"/>.
    /// </summary>
    private static Graph WarningGraph(TaskBody check)
    {
        var builder = new GraphBuilder();
        builder.Task("noisy", context =>
        {
            for (var entity = 1; entity <= 102; entity++)
            {
                context.AddWarning($"entity {entity} has no region");
            }

            return Task.CompletedTask;
        });
        builder.Task("quiet", context =>
        {
            context.AddWarning("entity 3 has a bad date");
            return Task.CompletedTask;
        });
        builder.Task("check", check);
        return builder.Build();
    }

    private static Task ChecksTwice(TaskContext context)
    {
        context.AddWarning("entity 9 was checked twice");
        return Task.CompletedTask;
    }
}
