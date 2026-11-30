using Dagline.TestSupport;

namespace Dagline.Tests;

/// <summary>
/// The anchor of the journal format promise: a later Dagline reads every journal format an earlier release wrote. Each journal in
/// <c>CompatibilityJournals</c> is in format version 1, save that its user and machine are generic, and none is ever regenerated:
/// a change that breaks these tests breaks journals that operators hold.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><c>20261111T041200Z-fa4fa4</c>, as 0.1.0 wrote it: one incomplete run, with a reported failure and a checkpoint.</item>
/// <item><c>20261129T090000Z-8a74d7</c>, complete: no description, a limit, kept lines with more omitted, a cleared checkpoint.</item>
/// <item><c>20261129T100000Z-77fbe6</c>, stopped over two runs: an unexpected failure, then a set-aside and a cancelled task.</item>
/// <item><c>20261129T110000Z-d30634</c>, died: two tasks started and never settled, one with a checkpoint saved, one with it cleared.</item>
/// <item><c>20261129T120000Z-c46e73</c>, unrecorded: a settle write failed, so the file has neither that settle nor a run end.</item>
/// <item><c>20261129T130000Z-dc020a</c>, torn: a died run whose last line was cut inside it, with no final line feed.</item>
/// </list>
/// The five from 2026-11-29 were written by the release after 0.1.0, still format version 1, on a fixed fake clock.
/// </remarks>
public class JournalCompatibilityTests
{
    private const string _id = "20261111T041200Z-fa4fa4";
    private const string _completeId = "20261129T090000Z-8a74d7";
    private const string _stoppedId = "20261129T100000Z-77fbe6";
    private const string _diedId = "20261129T110000Z-d30634";
    private const string _unrecordedId = "20261129T120000Z-c46e73";
    private const string _tornId = "20261129T130000Z-dc020a";
    private static readonly DateTimeOffset _created = new(2026, 11, 11, 4, 12, 0, TimeSpan.Zero);

    [Test]
    public async Task A_version_1_journal_is_listed_with_each_field_it_recorded()
    {
        using var temporary = CopyOfVersion1Journal(_id);

        var summary = (await Journals.ListAsync(temporary.Path)).Journals.ShouldHaveSingleItem();

        summary.Id.ShouldBe(_id);
        summary.Created.ShouldBe(_created);
        summary.Description.ShouldBe("all shards");
        summary.Runs.ShouldBe(1);
        var latestRun = summary.LatestRun.ShouldNotBeNull();
        (latestRun.Started, latestRun.Ended, latestRun.User, latestRun.Machine)
            .ShouldBe((_created, _created.AddSeconds(5), "operator", "build-host"));
        summary.Ending.ShouldBe(JournalEnding.Incomplete);
        summary.IsFinished.ShouldBeFalse();
        summary.Counts[NodeStatus.Succeeded].ShouldBe(1);
        summary.Counts[NodeStatus.Failed].ShouldBe(1);
        summary.Counts[NodeStatus.Blocked].ShouldBe(1);
        summary.Counts.Total.ShouldBe(3);
    }

    [Test]
    public async Task A_version_1_journal_is_continued_with_its_earlier_success_and_its_checkpoint()
    {
        using var temporary = CopyOfVersion1Journal(_id);
        var loads = 0;
        string? exportCheckpoint = null;
        var builder = new GraphBuilder();
        var shard = builder.Group("shard-1");
        var load = shard.Task("load", _ =>
        {
            loads++;
            return Task.CompletedTask;
        });
        var export = shard.Task("export", context =>
        {
            exportCheckpoint = context.Checkpoint;
            return Task.CompletedTask;
        }).Requires(load);
        var report = builder.Task("report", _ => Task.CompletedTask).Requires(export);

        var run = await Runner.RunAsync(builder.Build(), new RunOptions { Journal = QuickJournal.Continue(temporary.Path, _id) });

        run.Outcome.ShouldBe(RunOutcome.Complete);
        (run.Snapshot.Journal!.Id, run.Snapshot.Journal.Description, run.Snapshot.Journal.Run).ShouldBe((_id, "all shards", 2));
        loads.ShouldBe(0);
        var loaded = run.Snapshot[load.Path];
        loaded.IsEarlierSuccess.ShouldBeTrue();
        loaded.Message.ShouldBe("loaded 3 files");
        loaded.Detail.ShouldBe(["file-1", "file-2", "file-3"]);
        loaded.Warnings.ShouldBe(["file-2 was empty"]);
        exportCheckpoint.ShouldBe("job-17");
        run.Snapshot[export.Path].Status.ShouldBe(NodeStatus.Succeeded);
        run.Snapshot[report.Path].Status.ShouldBe(NodeStatus.Succeeded);
        await ShouldListContinued(temporary.Path, runs: 2, JournalEnding.Complete);
    }

    [Test]
    public async Task A_complete_journal_is_listed_with_no_description()
    {
        using var temporary = CopyOfVersion1Journal(_completeId);

        var summary = (await Journals.ListAsync(temporary.Path)).Journals.ShouldHaveSingleItem();

        var created = new DateTimeOffset(2026, 11, 29, 9, 0, 0, TimeSpan.Zero);
        summary.Id.ShouldBe(_completeId);
        summary.Created.ShouldBe(created);
        summary.Description.ShouldBeNull();
        summary.Runs.ShouldBe(1);
        var latestRun = summary.LatestRun.ShouldNotBeNull();
        (latestRun.Started, latestRun.Ended, latestRun.User, latestRun.Machine)
            .ShouldBe((created, created.AddSeconds(5), "operator", "build-host"));
        summary.Ending.ShouldBe(JournalEnding.Complete);
        summary.IsFinished.ShouldBeTrue();
        summary.Counts[NodeStatus.Succeeded].ShouldBe(3);
        summary.Counts.Total.ShouldBe(3);
    }

    [Test]
    public async Task A_complete_journal_is_continued_with_every_task_an_earlier_success_its_omitted_counts_kept()
    {
        using var temporary = CopyOfVersion1Journal(_completeId);
        var bodies = 0;
        var builder = new GraphBuilder();
        var extract = builder.Task("extract", _ => Ran(ref bodies)).Limit("database");
        var stage = builder.Task("stage", _ => Ran(ref bodies)).Requires(extract);
        var publish = builder.Task("publish", _ => Ran(ref bodies)).Requires(stage);

        var run = await Runner.RunAsync(
            builder.Build(),
            new RunOptions
            {
                Journal = QuickJournal.Continue(temporary.Path, _completeId),
                Limits = new Dictionary<string, int> { ["database"] = 2 },
            });

        run.Outcome.ShouldBe(RunOutcome.Complete);
        (run.Snapshot.Journal!.Description, run.Snapshot.Journal.Run).ShouldBe((null, 2));
        bodies.ShouldBe(0);
        var extracted = run.Snapshot[extract.Path];
        extracted.IsEarlierSuccess.ShouldBeTrue();
        extracted.Message.ShouldBe("extracted 103 rows");
        extracted.Detail.ShouldBe([.. Enumerable.Range(1, 100).Select(row => $"row-{row}")]);
        extracted.DetailOmitted.ShouldBe(3);
        extracted.Warnings.ShouldBe([.. Enumerable.Range(1, 100).Select(row => $"row-{row} had no key")]);
        extracted.WarningsOmitted.ShouldBe(1);
        run.Snapshot[stage.Path].IsEarlierSuccess.ShouldBeTrue();
        run.Snapshot[stage.Path].Message.ShouldBe("staged 103 rows");
        run.Snapshot[publish.Path].IsEarlierSuccess.ShouldBeTrue();
        await ShouldListContinued(temporary.Path, runs: 2, JournalEnding.Complete);
    }

    [Test]
    public async Task A_journal_stopped_over_two_runs_is_listed_with_its_set_aside_task_pending_and_its_cancelled_task()
    {
        using var temporary = CopyOfVersion1Journal(_stoppedId);

        var summary = (await Journals.ListAsync(temporary.Path)).Journals.ShouldHaveSingleItem();

        var created = new DateTimeOffset(2026, 11, 29, 10, 0, 0, TimeSpan.Zero);
        summary.Id.ShouldBe(_stoppedId);
        summary.Created.ShouldBe(created);
        summary.Description.ShouldBe("nightly");
        summary.Runs.ShouldBe(2);
        var latestRun = summary.LatestRun.ShouldNotBeNull();
        (latestRun.Started, latestRun.Ended, latestRun.User, latestRun.Machine)
            .ShouldBe((created.AddMinutes(30).AddSeconds(4), created.AddMinutes(30).AddSeconds(6), "operator", "build-host"));
        summary.Ending.ShouldBe(JournalEnding.Stopped);
        summary.IsFinished.ShouldBeFalse();
        summary.Counts[NodeStatus.Succeeded].ShouldBe(2);
        summary.Counts[NodeStatus.Blocked].ShouldBe(1);
        summary.Counts[NodeStatus.Cancelled].ShouldBe(1);
        summary.Counts[NodeStatus.Pending].ShouldBe(1);
        summary.Counts.Total.ShouldBe(5);
    }

    [Test]
    public async Task A_journal_stopped_over_two_runs_is_continued_with_the_stopped_task_s_checkpoint_and_its_set_aside_task_run_again()
    {
        using var temporary = CopyOfVersion1Journal(_stoppedId);
        string? fetchCheckpoint = null;
        var audits = 0;
        var builder = new GraphBuilder();
        var fetch = builder.Task("fetch", context =>
        {
            fetchCheckpoint = context.Checkpoint;
            return Task.CompletedTask;
        });
        var audit = builder.Task("audit", _ => Ran(ref audits)).After(fetch);

        var run = await Runner.RunAsync(builder.Build(), new RunOptions { Journal = QuickJournal.Continue(temporary.Path, _stoppedId) });

        run.Outcome.ShouldBe(RunOutcome.Complete);
        (run.Snapshot.Journal!.Description, run.Snapshot.Journal.Run).ShouldBe(("nightly", 3));
        fetchCheckpoint.ShouldBe("page-7");
        run.Snapshot[fetch.Path].Status.ShouldBe(NodeStatus.Succeeded);
        audits.ShouldBe(1);
        run.Snapshot[audit.Path].IsEarlierSuccess.ShouldBeFalse();
        (run.Snapshot.JournalPathsNotInGraph, run.Snapshot.JournalPathsNotInGraphUnsucceeded).ShouldBe((3, 1));
        await ShouldListContinued(temporary.Path, runs: 3, JournalEnding.Complete);
    }

    [Test]
    public async Task A_journal_whose_run_died_is_listed_died_with_its_unsettled_tasks_running()
    {
        using var temporary = CopyOfVersion1Journal(_diedId);

        var summary = (await Journals.ListAsync(temporary.Path)).Journals.ShouldHaveSingleItem();

        var created = new DateTimeOffset(2026, 11, 29, 11, 0, 0, TimeSpan.Zero);
        summary.Id.ShouldBe(_diedId);
        summary.Created.ShouldBe(created);
        summary.Description.ShouldBeNull();
        summary.Runs.ShouldBe(1);
        var latestRun = summary.LatestRun.ShouldNotBeNull();
        (latestRun.Started, latestRun.Ended, latestRun.User, latestRun.Machine).ShouldBe((created, null, "operator", "build-host"));
        summary.Ending.ShouldBe(JournalEnding.Died);
        summary.IsFinished.ShouldBeFalse();
        summary.Counts[NodeStatus.Succeeded].ShouldBe(1);
        summary.Counts[NodeStatus.Running].ShouldBe(2);
        summary.Counts.Total.ShouldBe(3);
    }

    [Test]
    public async Task A_journal_whose_run_died_is_continued_with_the_saved_checkpoint_handed_back_and_the_cleared_one_empty()
    {
        using var temporary = CopyOfVersion1Journal(_diedId);
        var scans = 0;
        string? copyCheckpoint = null;
        string? indexCheckpoint = null;
        var builder = new GraphBuilder();
        var scan = builder.Task("scan", _ => Ran(ref scans));
        builder.Task("copy", context =>
        {
            copyCheckpoint = context.Checkpoint;
            return Task.CompletedTask;
        }).Requires(scan);
        builder.Task("index", context =>
        {
            indexCheckpoint = context.Checkpoint;
            return Task.CompletedTask;
        }).Requires(scan);

        var run = await Runner.RunAsync(builder.Build(), new RunOptions { Journal = QuickJournal.Continue(temporary.Path, _diedId) });

        run.Outcome.ShouldBe(RunOutcome.Complete);
        run.Snapshot.Journal!.Run.ShouldBe(2);
        scans.ShouldBe(0);
        run.Snapshot[scan.Path].IsEarlierSuccess.ShouldBeTrue();
        run.Snapshot[scan.Path].Message.ShouldBe("scanned 2 sources");
        copyCheckpoint.ShouldBe("part-3");
        indexCheckpoint.ShouldBe("");
        await ShouldListContinued(temporary.Path, runs: 2, JournalEnding.Complete);
    }

    [Test]
    public async Task A_journal_whose_run_was_unrecorded_is_listed_died_with_the_task_whose_settle_was_lost_running()
    {
        using var temporary = CopyOfVersion1Journal(_unrecordedId);

        var summary = (await Journals.ListAsync(temporary.Path)).Journals.ShouldHaveSingleItem();

        var created = new DateTimeOffset(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);
        summary.Id.ShouldBe(_unrecordedId);
        summary.Created.ShouldBe(created);
        summary.Description.ShouldBe("load and transform");
        summary.Runs.ShouldBe(1);
        var latestRun = summary.LatestRun.ShouldNotBeNull();
        (latestRun.Started, latestRun.Ended, latestRun.User, latestRun.Machine).ShouldBe((created, null, "operator", "build-host"));
        summary.Ending.ShouldBe(JournalEnding.Died);
        summary.IsFinished.ShouldBeFalse();
        summary.Counts[NodeStatus.Succeeded].ShouldBe(1);
        summary.Counts[NodeStatus.Running].ShouldBe(1);
        summary.Counts.Total.ShouldBe(2);
    }

    [Test]
    public async Task A_journal_whose_run_was_unrecorded_is_continued_with_the_task_whose_settle_was_lost_run_again()
    {
        using var temporary = CopyOfVersion1Journal(_unrecordedId);
        var loads = 0;
        var transforms = 0;
        var builder = new GraphBuilder();
        var load = builder.Task("load", _ => Ran(ref loads));
        var transform = builder.Task("transform", _ => Ran(ref transforms)).Requires(load);
        var notify = builder.Task("notify", _ => Task.CompletedTask).Requires(transform);

        var run = await Runner.RunAsync(builder.Build(), new RunOptions { Journal = QuickJournal.Continue(temporary.Path, _unrecordedId) });

        run.Outcome.ShouldBe(RunOutcome.Complete);
        (run.Snapshot.Journal!.Description, run.Snapshot.Journal.Run).ShouldBe(("load and transform", 2));
        loads.ShouldBe(0);
        var loaded = run.Snapshot[load.Path];
        loaded.IsEarlierSuccess.ShouldBeTrue();
        loaded.Message.ShouldBe("loaded 2 batches");
        loaded.Detail.ShouldBe(["batch-1", "batch-2"]);
        transforms.ShouldBe(1);
        run.Snapshot[transform.Path].IsEarlierSuccess.ShouldBeFalse();
        run.Snapshot[notify.Path].Status.ShouldBe(NodeStatus.Succeeded);
        await ShouldListContinued(temporary.Path, runs: 2, JournalEnding.Complete);
    }

    [Test]
    public async Task A_journal_with_a_torn_last_line_is_listed_died_without_the_torn_settle()
    {
        using var temporary = CopyOfVersion1Journal(_tornId);

        var summary = (await Journals.ListAsync(temporary.Path)).Journals.ShouldHaveSingleItem();

        var created = new DateTimeOffset(2026, 11, 29, 13, 0, 0, TimeSpan.Zero);
        summary.Id.ShouldBe(_tornId);
        summary.Created.ShouldBe(created);
        summary.Description.ShouldBe("download and unpack");
        summary.Runs.ShouldBe(1);
        var latestRun = summary.LatestRun.ShouldNotBeNull();
        (latestRun.Started, latestRun.Ended, latestRun.User, latestRun.Machine).ShouldBe((created, null, "operator", "build-host"));
        summary.Ending.ShouldBe(JournalEnding.Died);
        summary.IsFinished.ShouldBeFalse();
        summary.Counts[NodeStatus.Succeeded].ShouldBe(1);
        summary.Counts[NodeStatus.Running].ShouldBe(1);
        summary.Counts.Total.ShouldBe(2);
    }

    [Test]
    public async Task A_journal_with_a_torn_last_line_is_continued_after_its_last_whole_line()
    {
        using var temporary = CopyOfVersion1Journal(_tornId);
        var downloads = 0;
        string? unpackCheckpoint = null;
        var builder = new GraphBuilder();
        var download = builder.Task("download", _ => Ran(ref downloads));
        var unpack = builder.Task("unpack", context =>
        {
            unpackCheckpoint = context.Checkpoint;
            return Task.CompletedTask;
        }).Requires(download);

        var run = await Runner.RunAsync(builder.Build(), new RunOptions { Journal = QuickJournal.Continue(temporary.Path, _tornId) });

        run.Outcome.ShouldBe(RunOutcome.Complete);
        run.Snapshot.Journal!.Run.ShouldBe(2);
        downloads.ShouldBe(0);
        run.Snapshot[download.Path].Message.ShouldBe("downloaded 4 files");
        unpackCheckpoint.ShouldBe("chunk-9");
        run.Snapshot[unpack.Path].IsEarlierSuccess.ShouldBeFalse();
        JournalEntries.Read(temporary.Combine($"{_tornId}.journal")).ShouldBe(
        [
            "header", "run started", "started download", "settled download", "started unpack", "checkpoint saved unpack",
            "run started", "started unpack", "settled unpack", "run ended",
        ]);
        await ShouldListContinued(temporary.Path, runs: 2, JournalEnding.Complete);
    }

    /// <summary>A directory of its own holding a copy of a checked-in journal, so that continuing it never changes the original.</summary>
    private static TemporaryDirectory CopyOfVersion1Journal(string id)
    {
        var temporary = new TemporaryDirectory();
        temporary.CopyIn(Path.Combine(AppContext.BaseDirectory, "CompatibilityJournals", $"{id}.journal"));
        return temporary;
    }

    /// <summary>Lists the one journal in <paramref name="directory"/> once a run has continued it: whole, one run more, its new ending.</summary>
    private static async Task ShouldListContinued(string directory, int runs, JournalEnding ending)
    {
        var listing = await Journals.ListAsync(directory);

        listing.Unreadable.ShouldBeEmpty();
        var summary = listing.Journals.ShouldHaveSingleItem();
        summary.Runs.ShouldBe(runs);
        summary.Ending.ShouldBe(ending);
    }

    private static Task Ran(ref int count)
    {
        count++;
        return Task.CompletedTask;
    }
}
