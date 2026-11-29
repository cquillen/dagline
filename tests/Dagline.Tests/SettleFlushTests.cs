using Dagline.Testing;
using Dagline.TestSupport;

namespace Dagline.Tests;

/// <summary>
/// A settle is flushed to the disk before what depends on it happens (ADR 0009), seen in a whole run: each test is one scripted
/// run on a journal of the default durability whose flushes are counted, and asserts on the count as it rises from a noted point,
/// so the header's flushes are not hard-coded.
/// </summary>
public class SettleFlushTests
{
    [Test]
    [NotInParallel(DiskHeavy.Key)]
    public async Task A_settle_is_flushed_to_the_disk_before_its_dependents_start_and_before_its_event_is_published()
    {
        using var temporary = new TemporaryDirectory();
        var flushes = new JournalFlushes();
        var reporter = new FlushCountReporter(flushes);
        var prepare = new PausedBody();
        var flushesWhenLoadStarted = -1;
        IReadOnlyList<string> entriesWhenLoadStarted = [];
        var builder = new GraphBuilder();
        var prepareTask = builder.Task("prepare", prepare.Body);
        builder.Task("load", _ =>
        {
            flushesWhenLoadStarted = flushes.Count;
            entriesWhenLoadStarted = JournalEntries.Read(JournalFileIn(temporary));
            return Task.CompletedTask;
        }).Requires(prepareTask);
        var run = ScriptedRun.Start(
            builder.Build(),
            new RunOptions { Journal = flushes.In(Journal.New(temporary.Path)), Reporters = [reporter] });
        run.Pump();
        await prepare.Started;
        var before = flushes.Count;

        prepare.Release();
        run.Pump();
        var result = run.Finish(TimeSpan.Zero);

        result.Outcome.ShouldBe(RunOutcome.Complete);
        flushesWhenLoadStarted.ShouldBe(before + 1);
        entriesWhenLoadStarted.ShouldContain("settled prepare");
        reporter.FlushesAt("prepare: running -> succeeded").ShouldBeGreaterThanOrEqualTo(before + 1);
        reporter.FlushesAt("load: ready -> running").ShouldBe(flushesWhenLoadStarted);
    }

    [Test]
    [NotInParallel(DiskHeavy.Key)]
    public async Task A_failure_and_the_tasks_it_blocks_are_flushed_in_one_write_before_an_after_task_starts()
    {
        using var temporary = new TemporaryDirectory();
        var flushes = new JournalFlushes();
        var a = new PausedBody();
        var flushesWhenCStarted = -1;
        IReadOnlyList<string> entriesWhenCStarted = [];
        var builder = new GraphBuilder();
        var aTask = builder.Task("a", a.Body);
        builder.Task("b", _ => Task.CompletedTask).Requires(aTask);
        builder.Task("c", _ =>
        {
            flushesWhenCStarted = flushes.Count;
            entriesWhenCStarted = JournalEntries.Read(JournalFileIn(temporary));
            return Task.CompletedTask;
        }).After(aTask);
        var run = ScriptedRun.Start(builder.Build(), new RunOptions { Journal = flushes.In(Journal.New(temporary.Path)) });
        run.Pump();
        await a.Started;
        var before = flushes.Count;

        a.Throw(new InvalidOperationException("the store is offline"));
        run.Pump();
        var result = run.Finish(TimeSpan.Zero);

        result.Snapshot[NodePath.Parse("b")].Status.ShouldBe(NodeStatus.Blocked);
        flushesWhenCStarted.ShouldBe(before + 1);
        entriesWhenCStarted.ShouldContain("settled a");
        entriesWhenCStarted.ShouldContain("settled b");
    }

    private static string JournalFileIn(TemporaryDirectory temporary)
        => Directory.GetFiles(temporary.Path, "*.journal").Single();

    /// <summary>Records each event it is handed as its line, with the journal's flush count at that moment.</summary>
    private sealed class FlushCountReporter(JournalFlushes flushes) : IReporter
    {
        private readonly List<(string Line, int Flushes)> _handed = [];

        public int FlushesAt(string line) => _handed.Single(handed => handed.Line == line).Flushes;

        public ValueTask OnEventAsync(RunEvent runEvent, Snapshot snapshot, CancellationToken cancellationToken)
        {
            _handed.Add((EventLine.Describe(runEvent), flushes.Count));
            return ValueTask.CompletedTask;
        }
    }
}
