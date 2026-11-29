using Dagline.Testing;
using Dagline.TestSupport;
using Microsoft.Extensions.Time.Testing;

namespace Dagline.Tests;

/// <summary>
/// The grace period: how long a stopped run waits for its running tasks before it lets go of them. Each test of a stop is one
/// scripted run that makes each thing happen in the order it means, on the scripted run's own clock, so none is repeated. Two are
/// about the real host and the system clock, and run once on them.
/// </summary>
public class GracePeriodTests
{
    private const string _leftBehind = "still running when the grace period ended";
    private static readonly DateTimeOffset _runStart = new(2026, 11, 11, 4, 12, 0, TimeSpan.Zero);

    [Test]
    public void The_grace_period_is_30_seconds_by_default()
    {
        new RunOptions { Journal = Journal.None }.GracePeriod.ShouldBe(TimeSpan.FromSeconds(30));
    }

    [Test]
    public async Task When_the_grace_period_runs_out_the_run_lets_go_of_its_running_tasks_in_declaration_order()
    {
        var slow = new PausedBody();
        var honour = new StoppedBody();
        var stuck = new PausedBody();
        var builder = new GraphBuilder();
        var slowTask = builder.Task("slow", slow.Body);
        builder.Task("honour", honour.Body);
        var stuckTask = builder.Task("stuck", stuck.Body);
        var tidy = builder.Task("tidy", _ => Task.CompletedTask).After(slowTask);
        var reporter = new RecordingReporter();
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None, Reporters = [reporter] });
        var runStart = run.TimeProvider.GetUtcNow();
        run.Pump();

        run.Advance(TimeSpan.FromSeconds(5));
        run.Run.Stop();
        run.Pump();
        reporter.Lines[^1].ShouldBe("honour: running -> cancelled");
        run.Advance(TimeSpan.FromSeconds(30));
        var result = run.Finish(TimeSpan.Zero);

        result.Outcome.ShouldBe(RunOutcome.Stopped);
        reporter.Lines.Skip(7).ShouldBe(
        [
            "stop requested",
            "honour: running -> cancelled",
            "grace period over",
            "slow: running -> cancelled",
            "stuck: running -> cancelled",
            "tidy: pending -> ready",
            "run ended: stopped",
        ]);
        var requested = reporter.Events.OfType<StopRequested>().Single();
        (requested.At, requested.By, requested.GracePeriod).ShouldBe((runStart.AddSeconds(5), StopRequester.App, TimeSpan.FromSeconds(30)));
        var graceEnded = reporter.Events.OfType<GraceEnded>().Single();
        graceEnded.At.ShouldBe(runStart.AddSeconds(35));
        result.Snapshot[slowTask.Path].Message.ShouldBe(_leftBehind);
        result.Snapshot[stuckTask.Path].Settled.ShouldBe(runStart.AddSeconds(35));
        result.Snapshot[tidy.Path].Status.ShouldBe(NodeStatus.Ready);
        result.Snapshot.RunningTasks.InUse.ShouldBe(0);
        (await slow.Started).CancellationToken.IsCancellationRequested.ShouldBeTrue();
    }

    [Test]
    public void A_task_let_go_of_when_the_grace_period_runs_out_says_the_grace_period_ended()
    {
        var load = new PausedBody();
        var builder = new GraphBuilder();
        var loadTask = builder.Task("load", async context =>
        {
            context.SetMessage("loaded 40 of 100 entities");
            await load.Body(context);
        });
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None, GracePeriod = TimeSpan.FromSeconds(10) });
        run.Pump();

        run.Run.Stop();
        run.Pump();
        run.Advance(TimeSpan.FromSeconds(10));
        var result = run.Finish(TimeSpan.Zero);

        result.Snapshot[loadTask.Path].Message.ShouldBe("still running when the grace period ended");
    }

    [Test]
    public void The_wait_ends_when_the_last_running_task_ends_before_the_grace_period_is_over()
    {
        var load = new StoppedBody();
        var builder = new GraphBuilder();
        builder.Task("load", load.Body);
        var reporter = new RecordingReporter();
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None, Reporters = [reporter] });
        var runStart = run.TimeProvider.GetUtcNow();
        run.Pump();

        run.Run.Stop();
        var result = run.Finish(TimeSpan.Zero);

        result.Outcome.ShouldBe(RunOutcome.Stopped);
        reporter.Events.OfType<GraceEnded>().ShouldBeEmpty();
        reporter.Lines[^1].ShouldBe("run ended: stopped");
        result.Snapshot.Ended.ShouldBe(runStart);
    }

    [Test]
    public async Task The_snapshot_carries_the_grace_period_and_the_deadline()
    {
        var clock = new FakeTimeProvider(_runStart);
        var load = new StoppedBody();
        var builder = new GraphBuilder();
        builder.Task("load", load.Body);
        using var stop = new CancellationTokenSource();
        var reporter = new RecordingReporter();

        var run = Runner.RunAsync(
            builder.Build(),
            new RunOptions { Journal = Journal.None, TimeProvider = clock, GracePeriod = TimeSpan.FromMinutes(2), Reporters = [reporter] },
            cancellationToken: stop.Token);
        await load.Started;
        clock.Advance(TimeSpan.FromSeconds(10));
        await stop.CancelAsync();
        var result = await run;

        var requestedAt = _runStart.AddSeconds(10);
        StopFacts(result.Snapshot).ShouldBe((requestedAt, TimeSpan.FromMinutes(2), requestedAt.AddMinutes(2), StopRequester.App));
    }

    [Test]
    [Arguments(-2)]
    [Arguments(-60_000)]
    public void A_negative_grace_period_is_one_more_problem_refused_before_the_run_exists(int milliseconds)
    {
        var builder = new GraphBuilder();
        builder.Task("load", _ => Task.CompletedTask);
        var reporter = new RecordingReporter();
        var gracePeriod = TimeSpan.FromMilliseconds(milliseconds);
        var options = new RunOptions { Journal = Journal.None, MaxRunningTasks = 0, GracePeriod = gracePeriod, Reporters = [reporter] };

        var exception = Should.Throw<RunConfigurationException>(() => { _ = Runner.RunAsync(builder.Build(), options); });

        exception.Message.Split(Environment.NewLine).ShouldBe(
        [
            "The options cannot be used to run the graph:",
            "- MaxRunningTasks is 0. It must be at least 1.",
            $"- The grace period is {gracePeriod}. It must be zero or more, or Timeout.InfiniteTimeSpan to wait with no limit.",
        ]);
        reporter.Events.ShouldBeEmpty();
    }

    [Test]
    [Arguments(42_949_672_940_001L)]
    [Arguments(long.MaxValue)]
    public void A_grace_period_beyond_the_timer_maximum_is_one_more_problem_refused_before_the_run_exists(long ticks)
    {
        var builder = new GraphBuilder();
        builder.Task("load", _ => Task.CompletedTask);
        var reporter = new RecordingReporter();
        var gracePeriod = TimeSpan.FromTicks(ticks);
        var options = new RunOptions { Journal = Journal.None, MaxRunningTasks = 0, GracePeriod = gracePeriod, Reporters = [reporter] };

        var exception = Should.Throw<RunConfigurationException>(() => { _ = Runner.RunAsync(builder.Build(), options); });

        exception.Message.Split(Environment.NewLine).ShouldBe(
        [
            "The options cannot be used to run the graph:",
            "- MaxRunningTasks is 0. It must be at least 1.",
            $"- The grace period is {gracePeriod}. It must be at most 49.17:02:47.2940000, about 49.7 days, or Timeout.InfiniteTimeSpan to wait with no limit.",
        ]);
        reporter.Events.ShouldBeEmpty();
    }

    [Test]
    public async Task A_grace_period_at_the_timer_maximum_is_allowed_on_the_system_clock()
    {
        // On the real host and the system clock, once: a scripted run puts a clock of its own in the system clock's place, and it
        // is the system clock's timer that must take the longest grace period. The body ends as soon as its token is signalled.
        var load = new StoppedBody();
        var builder = new GraphBuilder();
        builder.Task("load", load.Body);
        using var stop = new CancellationTokenSource();
        var gracePeriod = TimeSpan.FromMilliseconds(4_294_967_294L);

        var run = Runner.RunAsync(
            builder.Build(),
            new RunOptions { Journal = Journal.None, GracePeriod = gracePeriod },
            cancellationToken: stop.Token);
        await load.Started;
        await stop.CancelAsync();
        var result = await run;

        result.Outcome.ShouldBe(RunOutcome.Stopped);
        result.Snapshot.Stop!.GracePeriod.ShouldBe(gracePeriod);
    }

    [Test]
    public void A_task_left_behind_keeps_its_warnings_detail_and_frozen_progress_and_its_message_is_replaced()
    {
        var load = new PausedBody();
        var builder = new GraphBuilder();
        var loadTask = builder.Task("load", async context =>
        {
            context.SetStatusText("loading entities");
            context.SetCount(40, 100);
            context.AddWarning("entity 9 has no region");
            context.SetMessage("loaded 40 of 100 entities");
            context.AddDetail("stopped at entity 41");
            await load.Body(context);
        });
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None, GracePeriod = TimeSpan.Zero });
        run.Pump();

        run.Run.Stop();
        var result = run.Finish(TimeSpan.Zero);

        var leftBehind = result.Snapshot[loadTask.Path];
        leftBehind.Status.ShouldBe(NodeStatus.Cancelled);
        leftBehind.Message.ShouldBe(_leftBehind);
        leftBehind.StatusText.ShouldBe("loading entities");
        leftBehind.Count.ShouldBe(40);
        leftBehind.Total.ShouldBe(100);
        leftBehind.Warnings.ShouldBe(["entity 9 has no region"]);
        leftBehind.Detail.ShouldBe(["stopped at entity 41"]);
        leftBehind.Failure.ShouldBeNull();
    }

    [Test]
    public void A_task_left_behind_after_it_reported_a_failure_is_cancelled_and_blocks_nothing()
    {
        var load = new PausedBody();
        var builder = new GraphBuilder();
        var loadTask = builder.Task("load", async context =>
        {
            _ = context.Fail("2 bad entities", "entity 3: missing owner");
            await load.Body(context);
        });
        var publishTask = builder.Task("publish", _ => Task.CompletedTask).Requires(loadTask);
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None, GracePeriod = TimeSpan.Zero });
        run.Pump();

        run.Run.Stop();
        var result = run.Finish(TimeSpan.Zero);

        var leftBehind = result.Snapshot[loadTask.Path];
        leftBehind.Status.ShouldBe(NodeStatus.Cancelled);
        leftBehind.Failure.ShouldBeNull();
        leftBehind.Message.ShouldBe(_leftBehind);
        leftBehind.Detail.ShouldBe(["entity 3: missing owner"]);
        result.Snapshot[publishTask.Path].Status.ShouldBe(NodeStatus.Pending);
        result.Outcome.ShouldBe(RunOutcome.Stopped);
    }

    [Test]
    public void A_task_left_behind_with_a_waiting_scope_open_stops_waiting_immediately_before_it_is_cancelled()
    {
        var poll = new PausedBody();
        var builder = new GraphBuilder();
        builder.Task("job", async context =>
        {
            using (context.BeginWaiting("job 17 to finish"))
            {
                await poll.Body(context);
            }
        });
        var reporter = new RecordingReporter();
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None, GracePeriod = TimeSpan.Zero, Reporters = [reporter] });
        run.Pump();

        run.Run.Stop();
        run.Finish(TimeSpan.Zero);

        reporter.Lines.Skip(4).ShouldBe(
        [
            "stop requested",
            "grace period over",
            "waited job",
            "job: running -> cancelled",
            "run ended: stopped",
        ]);
    }

    [Test]
    public async Task What_a_task_left_behind_reports_does_nothing_and_its_context_still_answers()
    {
        var load = new PausedBody();
        var builder = new GraphBuilder();
        var prepare = builder.Task("prepare", _ => Task.CompletedTask);
        var loadTask = builder.Task("load", load.Body).Requires(prepare);
        var reporter = new RecordingReporter();
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None, GracePeriod = TimeSpan.Zero, Reporters = [reporter] });
        run.Pump();
        var context = await load.Started;

        run.Run.Stop();
        var result = run.Finish(TimeSpan.Zero);
        var events = reporter.Events.Count;
        context.SetStatusText("still going");
        context.SetCount(99, 100);
        context.AddWarning("late warning");
        context.SetMessage("late message");
        context.AddDetail("late detail");
        _ = context.Fail("late failure");
        context.BeginWaiting("late wait").Dispose();
        run.Pump();

        reporter.Events.Count.ShouldBe(events);
        run.Run.Current[loadTask.Path].ShouldBe(result.Snapshot[loadTask.Path]);
        context.StatusOf(prepare).ShouldBe(NodeStatus.Succeeded);
        context.Path.ShouldBe(loadTask.Path);
        context.TimeProvider.ShouldBeSameAs(run.TimeProvider);
        context.CancellationToken.IsCancellationRequested.ShouldBeTrue();
    }

    [Test]
    public async Task The_token_of_a_task_let_go_is_signalled_by_the_time_the_run_returns_without_waiting_for_its_callbacks()
    {
        // On the real host, once: a scripted run signals the tasks on the thread that pumps it, so a callback that blocks would
        // block the test, and it is the real host that must not wait for the callbacks. Had it waited, the run would not return
        // before the callback's 30 seconds were up, past the test's timeout.
        using var callbackMayEnd = new ManualResetEventSlim();
        var load = new PausedBody();
        var builder = new GraphBuilder();
        builder.Task("load", async context =>
        {
            using var blocking = context.CancellationToken.Register(() => callbackMayEnd.Wait(TimeSpan.FromSeconds(30)));
            await load.Body(context);
        });
        using var stop = new CancellationTokenSource();

        var run = Runner.RunAsync(builder.Build(), new RunOptions { Journal = Journal.None, GracePeriod = TimeSpan.Zero }, cancellationToken: stop.Token);
        var context = await load.Started;
        await stop.CancelAsync();
        var result = await run;
        var signalled = context.CancellationToken.IsCancellationRequested;
        callbackMayEnd.Set();

        result.Outcome.ShouldBe(RunOutcome.Stopped);
        signalled.ShouldBeTrue();
        load.Release();
    }

    // Apart from every other test: the unobserved-exception event is process-wide, so another test's exception would fail this one.
    [Test]
    [NotInParallel]
    [Arguments(false)]
    [Arguments(true)]
    public async Task A_body_let_go_that_ends_later_changes_nothing_and_raises_nothing(bool throws)
    {
        var unobserved = new List<Exception>();
        TaskScheduler.UnobservedTaskException += Record;
        try
        {
            await LetGoOfABodyThatEndsLater();

            GC.Collect();
            GC.WaitForPendingFinalizers();
            unobserved.ShouldBeEmpty();
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= Record;
        }

        async Task LetGoOfABodyThatEndsLater()
        {
            var load = new PausedBody();
            var ended = false;
            var builder = new GraphBuilder();
            var loadTask = builder.Task("load", async context =>
            {
                try
                {
                    await load.Body(context);
                }
                finally
                {
                    ended = true;
                }
            });
            var reporter = new RecordingReporter();
            var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = Journal.None, GracePeriod = TimeSpan.Zero, Reporters = [reporter] });
            run.Pump();

            run.Run.Stop();
            var result = run.Finish(TimeSpan.Zero);
            var events = reporter.Events.Count;
            if (throws)
            {
                load.Throw(new InvalidOperationException("the store went away"));
            }
            else
            {
                load.Release();
            }

            run.PumpBodies().ShouldBePositive();
            run.Pump();

            ended.ShouldBeTrue();
            reporter.Events.Count.ShouldBe(events);
            run.Run.Current[loadTask.Path].ShouldBe(result.Snapshot[loadTask.Path]);
            run.Run.Current[loadTask.Path].Status.ShouldBe(NodeStatus.Cancelled);
        }

        void Record(object? sender, UnobservedTaskExceptionEventArgs args)
        {
            lock (unobserved)
            {
                unobserved.Add(args.Exception);
            }
        }
    }

    private static (DateTimeOffset RequestedAt, TimeSpan GracePeriod, DateTimeOffset? Deadline, StopRequester By) StopFacts(Snapshot snapshot)
    {
        var stop = snapshot.Stop.ShouldNotBeNull();
        return (stop.RequestedAt, stop.GracePeriod, stop.Deadline, stop.By);
    }
}
