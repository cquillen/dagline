using Dagline.Testing;
using Dagline.TestSupport;
using Microsoft.Extensions.Time.Testing;

namespace Dagline.Tests;

/// <summary>
/// A journal write that fails (ADR 0015): the core knows the write's result before it decides what follows it, so nothing starts
/// after a failed write, Dagline applies a stop unless one has been applied, and the run waits out the grace period for a task
/// still running and ends unrecorded, with no end entry, so the journal lists it as died. Each test is one scripted run that
/// fails one write through the journal write hook, so none is repeated.
/// </summary>
public class FailedJournalWriteTests
{
    private static readonly DateTimeOffset _runStart = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task A_settle_that_cannot_be_written_stops_the_run_and_the_run_ends_unrecorded_with_the_error()
    {
        using var temporary = new TemporaryDirectory();
        var fails = new PausedBody();
        var slow = new PausedBody();
        var builder = new GraphBuilder();
        var failsTask = builder.Task("fails", fails.Body);
        var slowTask = builder.Task("slow", slow.Body);
        var later = builder.Task("later", _ => Task.CompletedTask).After(slowTask);
        var reporter = new RecordingReporter();
        var journal = JournalWriteFailure.SettleOf("fails").In(QuickJournal.New(temporary.Path));
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = journal, Reporters = [reporter] });
        var runStart = run.TimeProvider.GetUtcNow();
        run.Pump();

        fails.Release();
        run.Pump();
        reporter.Lines[^1].ShouldBe("stop requested");
        run.Advance(TimeSpan.FromSeconds(30));
        var result = run.Finish(TimeSpan.Zero);

        result.JournalError.ShouldBeOfType<IOException>();
        reporter.Lines.Skip(5).ShouldBe(
        [
            "fails: running -> succeeded",
            "stop requested",
            "grace period over",
            "slow: running -> cancelled",
            "later: pending -> ready",
            "run ended: unrecorded",
        ]);
        ShouldHaveStoppedWaitedOutTheGracePeriodAndEndedUnrecorded(reporter, result, runStart);
        (await slow.Started).CancellationToken.IsCancellationRequested.ShouldBeTrue();
        result.Snapshot[failsTask.Path].Status.ShouldBe(NodeStatus.Succeeded);
        result.Snapshot[later.Path].Status.ShouldBe(NodeStatus.Ready);

        JournalEntries.Read(TheJournalIn(temporary)).ShouldBe(["header", "run started", "started fails", "started slow"]);
        var listed = (await Journals.ListAsync(temporary.Path)).Journals.ShouldHaveSingleItem();
        listed.Ending.ShouldBe(JournalEnding.Died);
        (listed.Runs, listed.LatestRun!.Started, listed.LatestRun.Ended).ShouldBe((1, runStart, null));
    }

    [Test]
    public async Task Neither_a_drain_nor_the_apps_token_shortens_the_grace_period_of_a_stop_Dagline_asked_for()
    {
        using var temporary = new TemporaryDirectory();
        var fails = new PausedBody();
        var slow = new PausedBody();
        var builder = new GraphBuilder();
        builder.Task("fails", fails.Body);
        builder.Task("slow", slow.Body);
        using var stop = new CancellationTokenSource();
        var reporter = new RecordingReporter();
        var journal = JournalWriteFailure.SettleOf("fails").In(QuickJournal.New(temporary.Path));
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = journal, Reporters = [reporter] }, stop.Token);
        var runStart = run.TimeProvider.GetUtcNow();
        run.Pump();

        fails.Release();
        run.Pump();
        reporter.Lines[^1].ShouldBe("stop requested");
        run.Run.Drain();
        await stop.CancelAsync();
        run.Pump();
        var beforeTheEnd = run.Run.Current;
        run.Advance(TimeSpan.FromSeconds(30));
        var result = run.Finish(TimeSpan.Zero);

        beforeTheEnd[NodePath.Parse("slow")].Status.ShouldBe(NodeStatus.Running);
        reporter.Lines.ShouldNotContain("drain requested");
        reporter.Events.OfType<StopRequested>().ShouldHaveSingleItem().By.ShouldBe(StopRequester.Dagline);
        ShouldHaveStoppedWaitedOutTheGracePeriodAndEndedUnrecorded(reporter, result, runStart);
        result.Snapshot.Drain.ShouldBeNull();
    }

    [Test]
    public async Task A_checkpoint_save_that_cannot_be_written_throws_to_the_task_stops_the_run_and_the_run_ends_unrecorded_with_the_error()
    {
        using var temporary = new TemporaryDirectory();
        var slow = new PausedBody();
        Exception? thrownToTheTask = null;
        var builder = new GraphBuilder();
        var saves = builder.Task("saves", async context =>
        {
            await slow.Started;
            try
            {
                await context.SaveCheckpointAsync("job-17");
            }
            catch (Exception thrown)
            {
                thrownToTheTask = thrown;
                throw;
            }
        });
        var slowTask = builder.Task("slow", slow.Body);
        var later = builder.Task("later", _ => Task.CompletedTask).After(slowTask);
        var reporter = new RecordingReporter();
        var journal = JournalWriteFailure.CheckpointSaveOf("saves").In(QuickJournal.New(temporary.Path));
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = journal, Reporters = [reporter] });
        var runStart = run.TimeProvider.GetUtcNow();

        run.Pump();
        reporter.Lines[^1].ShouldBe("saves: running -> failed");
        run.Advance(TimeSpan.FromSeconds(30));
        var result = run.Finish(TimeSpan.Zero);

        var thrown = thrownToTheTask.ShouldBeOfType<JournalWriteException>();
        thrown.InnerException.ShouldBeOfType<IOException>();
        result.JournalError.ShouldBe(thrown.InnerException);
        reporter.Lines.Skip(5).ShouldBe(
        [
            "stop requested",
            "saves: running -> failed",
            "grace period over",
            "slow: running -> cancelled",
            "later: pending -> ready",
            "run ended: unrecorded",
        ]);
        ShouldHaveStoppedWaitedOutTheGracePeriodAndEndedUnrecorded(reporter, result, runStart);
        (await slow.Started).CancellationToken.IsCancellationRequested.ShouldBeTrue();
        result.Snapshot[saves.Path].Status.ShouldBe(NodeStatus.Failed);
        result.Snapshot[slowTask.Path].Status.ShouldBe(NodeStatus.Cancelled);
        result.Snapshot[later.Path].Status.ShouldBe(NodeStatus.Ready);

        JournalEntries.Read(TheJournalIn(temporary)).ShouldBe(["header", "run started", "started saves", "started slow"]);
        var listed = (await Journals.ListAsync(temporary.Path)).Journals.ShouldHaveSingleItem();
        listed.Ending.ShouldBe(JournalEnding.Died);
        (listed.Runs, listed.LatestRun!.Started, listed.LatestRun.Ended).ShouldBe((1, runStart, null));
    }

    /// <summary>
    /// The stop a failed journal write asks for: Dagline asks at the start of the run with the default grace period, waits it out,
    /// and the run ends unrecorded, its end, its result and its final snapshot alike, with the file system's failure beside it.
    /// </summary>
    private static void ShouldHaveStoppedWaitedOutTheGracePeriodAndEndedUnrecorded(RecordingReporter reporter, RunResult result, DateTimeOffset runStart)
    {
        var requested = reporter.Events.OfType<StopRequested>().Single();
        (requested.At, requested.By, requested.GracePeriod).ShouldBe((runStart, StopRequester.Dagline, TimeSpan.FromSeconds(30)));
        var graceEnded = reporter.Events.OfType<GraceEnded>().Single();
        graceEnded.At.ShouldBe(runStart.AddSeconds(30));
        var ended = reporter.Events.OfType<RunEnded>().Single();
        (ended.Outcome, ended.JournalError).ShouldBe((RunOutcome.Unrecorded, result.JournalError));
        result.JournalError.ShouldBeOfType<IOException>();
        (result.Outcome, result.Snapshot.Outcome).ShouldBe((RunOutcome.Unrecorded, RunOutcome.Unrecorded));
    }

    private static string TheJournalIn(TemporaryDirectory temporary) => Directory.GetFiles(temporary.Path, "*.journal").Single();

    [Test]
    public async Task A_settle_whose_write_fails_is_still_published_and_its_dependents_become_ready_but_none_starts()
    {
        using var temporary = new TemporaryDirectory();
        var builder = new GraphBuilder();
        var load = builder.Task("load", _ => Task.CompletedTask);
        var publish = builder.Task("publish", _ => Task.CompletedTask).Requires(load);
        var reporter = new RecordingReporter();
        var journal = JournalWriteFailure.SettleOf("load").In(QuickJournal.New(temporary.Path));

        var result = ScriptedRun.Start(builder.Build(), Options(journal, reporter)).Finish(TimeSpan.Zero);

        reporter.Lines.ShouldBe(
        [
            "run started",
            "load: pending -> ready",
            "load: ready -> running",
            "load: running -> succeeded",
            "publish: pending -> ready",
            "stop requested",
            "run ended: unrecorded",
        ]);
        reporter.Events.OfType<StopRequested>().Single().By.ShouldBe(StopRequester.Dagline);
        ShouldHaveEndedUnrecorded(result, reporter);
        result.Snapshot[publish.Path].Status.ShouldBe(NodeStatus.Ready);
        JournalEntries.Read(TheJournalIn(temporary)).ShouldBe(["header", "run started", "started load"]);
        await ShouldBeListedAsDiedAndFree(temporary);
    }

    [Test]
    public async Task A_start_entry_whose_write_fails_starts_nothing_and_the_task_gives_back_its_slots_and_stays_ready()
    {
        using var temporary = new TemporaryDirectory();
        var builder = new GraphBuilder();
        var load = builder.Task("load", _ => Task.CompletedTask);
        var output = builder.Group("output");
        var publish = output.Task("publish", _ => Task.CompletedTask).Requires(load).Limit("database");
        var reporter = new RecordingReporter();
        var journal = JournalWriteFailure.StartOf("output/publish").In(QuickJournal.New(temporary.Path));
        var options = Options(journal, reporter) with { Limits = new Dictionary<string, int> { ["database"] = 1 } };

        var result = ScriptedRun.Start(builder.Build(), options).Finish(TimeSpan.Zero);

        reporter.Lines.ShouldBe(
        [
            "run started",
            "load: pending -> ready",
            "load: ready -> running",
            "load: running -> succeeded",
            "output/publish: pending -> ready",
            "stop requested",
            "run ended: unrecorded",
        ]);
        ShouldHaveEndedUnrecorded(result, reporter);
        var task = result.Snapshot[publish.Path];
        (task.Status, task.Started).ShouldBe((NodeStatus.Ready, null));
        (result.Snapshot.RunningTasks.InUse, result.Snapshot.Limits["database"].InUse).ShouldBe((0, 0));
        var group = result.Snapshot[output.Path];
        (group.Status, group.Counts[NodeStatus.Ready], group.Counts[NodeStatus.Running]).ShouldBe((NodeStatus.Ready, 1, 0));
        (result.Snapshot.Counts[NodeStatus.Ready], result.Snapshot.Counts[NodeStatus.Running]).ShouldBe((1, 0));
        JournalEntries.Read(TheJournalIn(temporary)).ShouldBe(["header", "run started", "started load", "settled load"]);
        await ShouldBeListedAsDiedAndFree(temporary);
    }

    [Test]
    public void The_run_s_start_entry_failing_publishes_the_run_s_start_and_the_ready_events_and_starts_nothing()
    {
        using var temporary = new TemporaryDirectory();
        var builder = new GraphBuilder();
        var load = builder.Task("load", _ => Task.CompletedTask);
        var store = builder.Task("store", _ => Task.CompletedTask);
        builder.Task("publish", _ => Task.CompletedTask).Requires(load);
        var reporter = new RecordingReporter();
        var journal = JournalWriteFailure.RunStart().In(QuickJournal.New(temporary.Path));

        var result = ScriptedRun.Start(builder.Build(), Options(journal, reporter)).Finish(TimeSpan.Zero);

        reporter.Lines.ShouldBe(
        [
            "run started",
            "load: pending -> ready",
            "store: pending -> ready",
            "stop requested",
            "run ended: unrecorded",
        ]);
        reporter.Events.OfType<StopRequested>().Single().By.ShouldBe(StopRequester.Dagline);
        ShouldHaveEndedUnrecorded(result, reporter);
        (result.Snapshot[load.Path].Status, result.Snapshot[store.Path].Status).ShouldBe((NodeStatus.Ready, NodeStatus.Ready));
        JournalEntries.Read(TheJournalIn(temporary)).ShouldBe(["header"]);
    }

    [Test]
    public async Task A_checkpoint_save_whose_write_fails_throws_to_the_task_and_is_answered_before_the_stop_is_applied()
    {
        using var temporary = new TemporaryDirectory();
        ScriptedRun? run = null;
        bool? stoppedWhenAnswered = null;
        Exception? thrownToTheTask = null;
        string? readBack = null;
        var builder = new GraphBuilder();
        var saves = builder.Task("saves", async context =>
        {
            var save = context.SaveCheckpointAsync("job-17", CancellationToken.None);
            _ = save.ContinueWith(
                _ => stoppedWhenAnswered = run!.Run.Current.Stop is not null,
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            try
            {
                await save;
            }
            catch (Exception thrown)
            {
                thrownToTheTask = thrown;
                readBack = context.Checkpoint;
                throw;
            }
        });
        var reporter = new RecordingReporter();
        var journal = JournalWriteFailure.CheckpointSaveOf("saves").In(QuickJournal.New(temporary.Path));

        run = ScriptedRun.Start(builder.Build(), Options(journal, reporter, TimeSpan.FromSeconds(30)));
        var result = run.Finish(TimeSpan.Zero);

        stoppedWhenAnswered.ShouldBe(false);
        var thrown = thrownToTheTask.ShouldBeOfType<JournalWriteException>();
        thrown.InnerException.ShouldBeOfType<IOException>();
        readBack.ShouldBe("");
        reporter.Lines.ShouldBe(
        [
            "run started",
            "saves: pending -> ready",
            "saves: ready -> running",
            "stop requested",
            "saves: running -> failed",
            "run ended: unrecorded",
        ]);
        reporter.Events.OfType<StopRequested>().Single().By.ShouldBe(StopRequester.Dagline);
        ShouldHaveEndedUnrecorded(result, reporter);
        result.JournalError.ShouldBe(thrown.InnerException);
        result.Snapshot[saves.Path].Status.ShouldBe(NodeStatus.Failed);
        JournalEntries.Read(TheJournalIn(temporary)).ShouldBe(["header", "run started", "started saves"]);
        await ShouldBeListedAsDiedAndFree(temporary);
    }

    [Test]
    public async Task A_save_made_after_an_earlier_write_failed_is_refused_with_that_failure_and_nothing_more_is_written()
    {
        using var temporary = new TemporaryDirectory();
        var fails = new PausedBody();
        var saver = new PausedBody();
        var builder = new GraphBuilder();
        builder.Task("fails", fails.Body);
        builder.Task("saver", saver.Body);
        var reporter = new RecordingReporter();
        var journal = JournalWriteFailure.SettleOf("fails").In(QuickJournal.New(temporary.Path));
        var run = ScriptedRun.Start(builder.Build(), Options(journal, reporter, TimeSpan.FromSeconds(30)));
        run.Pump();
        var context = await saver.Started;
        fails.Release();
        run.Pump();

        var save = context.SaveCheckpointAsync("job-18", CancellationToken.None);
        run.Pump();
        var refused = await Should.ThrowAsync<JournalWriteException>(save);
        saver.Release();
        var result = run.Finish(TimeSpan.Zero);

        refused.InnerException.ShouldBe(result.JournalError);
        result.JournalError.ShouldBeOfType<IOException>();
        context.Checkpoint.ShouldBe("");
        ShouldHaveEndedUnrecorded(result, reporter);
        JournalEntries.Read(TheJournalIn(temporary)).ShouldBe(["header", "run started", "started fails", "started saver"]);
    }

    [Test]
    public async Task The_run_s_end_entry_alone_failing_keeps_the_outcome_the_run_reached_and_the_error_is_kept_for_the_result()
    {
        using var temporary = new TemporaryDirectory();
        var builder = new GraphBuilder();
        var load = builder.Task("load", _ => Task.CompletedTask);
        builder.Task("publish", _ => Task.CompletedTask).Requires(load);
        var reporter = new RecordingReporter();
        var journal = JournalWriteFailure.EndOfRun().In(QuickJournal.New(temporary.Path));

        var result = ScriptedRun.Start(builder.Build(), Options(journal, reporter)).Finish(TimeSpan.Zero);

        result.Outcome.ShouldBe(RunOutcome.Complete);
        result.JournalError.ShouldBeOfType<IOException>();
        result.Snapshot.Outcome.ShouldBe(RunOutcome.Complete);
        var ended = reporter.Events.OfType<RunEnded>().Single();
        (ended.Outcome, ended.JournalError).ShouldBe((RunOutcome.Complete, result.JournalError));
        reporter.Events.OfType<StopRequested>().ShouldBeEmpty();
        JournalEntries.Read(TheJournalIn(temporary)).ShouldBe(
            ["header", "run started", "started load", "settled load", "started publish", "settled publish"]);
        await ShouldBeListedAsDiedAndFree(temporary);
        var listed = (await Journals.ListAsync(temporary.Path)).Journals.ShouldHaveSingleItem();
        (listed.Runs, listed.Counts.Settled, listed.Counts[NodeStatus.Succeeded]).ShouldBe((1, 2, 2));
    }

    [Test]
    public async Task A_write_that_fails_after_the_app_s_own_stop_publishes_no_second_stop_and_the_snapshot_still_says_the_app_asked()
    {
        using var temporary = new TemporaryDirectory();
        var load = new PausedBody();
        var builder = new GraphBuilder();
        builder.Task("load", load.Body);
        var reporter = new RecordingReporter();
        var journal = JournalWriteFailure.SettleOf("load").In(QuickJournal.New(temporary.Path));
        var run = ScriptedRun.Start(builder.Build(), Options(journal, reporter, TimeSpan.FromSeconds(30)));
        run.Pump();
        run.Run.Stop();
        run.Pump();

        load.Release();
        var result = run.Finish(TimeSpan.Zero);

        reporter.Lines.ShouldBe(
        [
            "run started",
            "load: pending -> ready",
            "load: ready -> running",
            "stop requested",
            "load: running -> succeeded",
            "run ended: unrecorded",
        ]);
        reporter.Events.OfType<StopRequested>().Single().By.ShouldBe(StopRequester.App);
        result.Snapshot.Stop!.By.ShouldBe(StopRequester.App);
        ShouldHaveEndedUnrecorded(result, reporter);
        JournalEntries.Read(TheJournalIn(temporary)).ShouldBe(["header", "run started", "started load"]);
        await ShouldBeListedAsDiedAndFree(temporary);
    }

    [Test]
    public void An_unrecorded_run_s_result_carries_the_reporter_errors()
    {
        using var temporary = new TemporaryDirectory();
        var builder = new GraphBuilder();
        builder.Task("load", _ => Task.CompletedTask);
        var reporter = new RecordingReporter();
        var broken = new InvalidOperationException("broken reporter");
        var failing = new ReporterThatFailsAtTheEnd(broken);
        var journal = JournalWriteFailure.SettleOf("load").In(QuickJournal.New(temporary.Path));
        var options = Options(journal, reporter) with { Reporters = [reporter, failing] };

        var result = ScriptedRun.Start(builder.Build(), options).Finish(TimeSpan.Zero);

        ShouldHaveEndedUnrecorded(result, reporter);
        var error = result.ReporterErrors.ShouldHaveSingleItem();
        (error.Reporter, error.Exception).ShouldBe((failing, broken));
        error.Event.ShouldBeOfType<RunEnded>().Outcome.ShouldBe(RunOutcome.Unrecorded);
    }

    [Test]
    public void The_stop_Dagline_applies_after_a_failed_write_has_the_reason_journal_write_failed()
    {
        using var temporary = new TemporaryDirectory();
        var fails = new PausedBody();
        var slow = new StoppedBody();
        var builder = new GraphBuilder();
        builder.Task("fails", fails.Body);
        builder.Task("slow", slow.Body);
        var reporter = new RecordingReporter();
        var journal = JournalWriteFailure.SettleOf("fails").In(QuickJournal.New(temporary.Path));
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = journal, Reporters = [reporter] });
        run.Pump();

        fails.Release();
        var result = run.Finish(TimeSpan.Zero);

        var requested = reporter.Events.ToList().FindIndex(runEvent => runEvent is StopRequested);
        reporter.Snapshots[requested].Stop!.Reason.ShouldBe(StopReason.JournalWriteFailed);
        result.Snapshot.Stop!.Reason.ShouldBe(StopReason.JournalWriteFailed);
    }

    [Test]
    public void A_write_that_fails_after_the_app_stopped_the_run_leaves_the_reason_app_asked()
    {
        using var temporary = new TemporaryDirectory();
        var slow = new StoppedBody();
        var builder = new GraphBuilder();
        builder.Task("slow", slow.Body);
        var reporter = new RecordingReporter();
        var journal = JournalWriteFailure.SettleOf("slow").In(QuickJournal.New(temporary.Path));
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = journal, Reporters = [reporter] });
        run.Pump();

        run.Run.Stop();
        var result = run.Finish(TimeSpan.Zero);

        result.JournalError.ShouldBeOfType<IOException>();
        reporter.Events.OfType<StopRequested>().ShouldHaveSingleItem().By.ShouldBe(StopRequester.App);
        result.Snapshot.Stop!.Reason.ShouldBe(StopReason.AppAsked);
    }

    [Test]
    public void A_run_whose_end_alone_could_not_be_written_says_the_journal_lists_it_as_died()
    {
        using var temporary = new TemporaryDirectory();
        var builder = new GraphBuilder();
        builder.Task("load", _ => Task.CompletedTask);
        var reporter = new RecordingReporter();
        var journal = JournalWriteFailure.EndOfRun().In(QuickJournal.New(temporary.Path));

        var result = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = journal, Reporters = [reporter] }).Finish(TimeSpan.Zero);

        var ended = reporter.Events.OfType<RunEnded>().Single();
        (ended.Outcome, ended.JournalError).ShouldBe((RunOutcome.Complete, result.JournalError));
        ended.JournalError.ShouldBeOfType<IOException>();
        ended.JournalListsTheRunAsDied.ShouldBeTrue();
    }

    [Test]
    public void An_unrecorded_run_does_not_say_the_journal_lists_it_as_died()
    {
        using var temporary = new TemporaryDirectory();
        var builder = new GraphBuilder();
        builder.Task("load", _ => Task.CompletedTask);
        var reporter = new RecordingReporter();
        var journal = JournalWriteFailure.SettleOf("load").In(QuickJournal.New(temporary.Path));

        ScriptedRun.Start(builder.Build(), new RunOptions { Journal = journal, Reporters = [reporter] }).Finish(TimeSpan.Zero);

        var ended = reporter.Events.OfType<RunEnded>().Single();
        ended.Outcome.ShouldBe(RunOutcome.Unrecorded);
        ended.JournalError.ShouldBeOfType<IOException>();
        ended.JournalListsTheRunAsDied.ShouldBeFalse();
    }

    private static RunOptions Options(Journal journal, RecordingReporter reporter, TimeSpan? gracePeriod = null)
        => new()
        {
            Journal = journal,
            Reporters = [reporter],
            TimeProvider = new FakeTimeProvider(_runStart),
            GracePeriod = gracePeriod ?? TimeSpan.Zero,
        };

    /// <summary>
    /// The run ended unrecorded: its result, its end and its final snapshot each have the run outcome unrecorded, and its result
    /// and its end each carry the file system's failure.
    /// </summary>
    private static void ShouldHaveEndedUnrecorded(RunResult result, RecordingReporter reporter)
    {
        result.Outcome.ShouldBe(RunOutcome.Unrecorded);
        result.JournalError.ShouldBeOfType<IOException>();
        var ended = reporter.Events.OfType<RunEnded>().Single();
        (ended.Outcome, ended.JournalError).ShouldBe((RunOutcome.Unrecorded, result.JournalError));
        result.Snapshot.Ended.ShouldNotBeNull();
        result.Snapshot.Outcome.ShouldBe(RunOutcome.Unrecorded);
    }

    /// <summary>The journal holds no end, so it is listed as died, and the run has let go of it, so it is not in use.</summary>
    private static async Task ShouldBeListedAsDiedAndFree(TemporaryDirectory temporary)
    {
        var listed = (await Journals.ListAsync(temporary.Path)).Journals.ShouldHaveSingleItem();
        listed.Ending.ShouldBe(JournalEnding.Died);
        listed.LatestRun!.Ended.ShouldBeNull();
    }

    /// <summary>A reporter that throws <paramref name="broken"/> when it is handed the run's end, and handles every other event.</summary>
    private sealed class ReporterThatFailsAtTheEnd(Exception broken) : IReporter
    {
        public ValueTask OnEventAsync(RunEvent runEvent, Snapshot snapshot, CancellationToken cancellationToken)
            => runEvent is RunEnded ? throw broken : ValueTask.CompletedTask;
    }
}
