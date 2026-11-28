using Dagline.TestSupport;

namespace Dagline.Tests;

/// <summary>
/// A journal write that fails while a task is still running: Dagline asks for a stop and the run waits out the grace period for
/// that task. Each such test is one scripted run on the scripted run's own clock, so none is repeated.
/// </summary>
public class FailedJournalWriteTests
{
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
        var run = ScriptedDriver.Start(builder.Build(), new RunOptions { Journal = journal, Reporters = [reporter] });
        var runStart = run.Scripted.TimeProvider.GetUtcNow();
        run.Pump();

        fails.Release();
        run.Pump();
        reporter.Lines[^1].ShouldBe("stop requested");
        run.Scripted.Advance(TimeSpan.FromSeconds(30));
        var result = await run.Finish();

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
        var run = ScriptedDriver.Start(builder.Build(), new RunOptions { Journal = journal, Reporters = [reporter] }, stop.Token);
        var runStart = run.Scripted.TimeProvider.GetUtcNow();
        run.Pump();

        fails.Release();
        run.Pump();
        reporter.Lines[^1].ShouldBe("stop requested");
        run.Drain();
        await stop.CancelAsync();
        run.Pump();
        var beforeTheEnd = run.Current;
        run.Scripted.Advance(TimeSpan.FromSeconds(30));
        var result = await run.Finish();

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
        var run = ScriptedDriver.Start(builder.Build(), new RunOptions { Journal = journal, Reporters = [reporter] });
        var runStart = run.Scripted.TimeProvider.GetUtcNow();

        run.Pump();
        reporter.Lines[^1].ShouldBe("saves: running -> failed");
        run.Scripted.Advance(TimeSpan.FromSeconds(30));
        var result = await run.Finish();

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

    [Test]
    public async Task A_run_end_that_cannot_be_written_leaves_the_run_its_outcome_and_the_journal_shows_the_run_as_having_died()
    {
        using var temporary = new TemporaryDirectory();
        var builder = new GraphBuilder();
        var first = builder.Task("first", _ => Task.CompletedTask);
        builder.Task("second", _ => Task.CompletedTask).After(first);
        var reporter = new RecordingReporter();
        var journal = JournalWriteFailure.EndOfRun().In(Journal.New(temporary.Path));

        var result = await Runner.RunAsync(builder.Build(), new RunOptions { Journal = journal, Reporters = [reporter] });

        result.Outcome.ShouldBe(RunOutcome.Complete);
        result.JournalError.ShouldBeOfType<IOException>();
        var ended = reporter.Events.OfType<RunEnded>().Single();
        (ended.Outcome, ended.JournalError).ShouldBe((RunOutcome.Complete, result.JournalError));
        reporter.Events.OfType<StopRequested>().ShouldBeEmpty();
        var listed = (await Journals.ListAsync(temporary.Path)).Journals.ShouldHaveSingleItem();
        listed.Ending.ShouldBe(JournalEnding.Died);
        (listed.Runs, listed.LatestRun!.Ended).ShouldBe((1, null));
        (listed.Counts.Settled, listed.Counts[NodeStatus.Succeeded]).ShouldBe((2, 2));
        JournalEntries.Read(TheJournalIn(temporary)).ShouldBe(
            ["header", "run started", "started first", "settled first", "started second", "settled second"]);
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
}
