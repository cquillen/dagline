using Dagline.TestSupport;
using Microsoft.Extensions.Time.Testing;
using Spectre.Console;
using Spectre.Console.Testing;

namespace Dagline.Spectre.Tests;

public class SummaryTests
{
    [Test]
    public async Task A_complete_run_with_no_journal_and_no_warnings_prints_only_its_outcome_duration_and_counts()
    {
        var a = new PausedBody();
        var builder = new GraphBuilder();
        builder.Task("a", a.Body);
        builder.Task("b", _ => Task.CompletedTask);

        await using var display = await DisplayRun.StartAsync(builder.Build(), 60, 20);
        await a.Started;
        display.Clock.Advance(TimeSpan.FromSeconds(75));
        a.Release();
        var summary = await display.EndAsync();

        summary.ShouldBe(
        [
            new string('─', 60),
            "Run complete  1m 15s",
            "✓ 2 succeeded",
        ]);
    }

    [Test]
    public async Task A_continuing_run_names_its_journal_and_says_what_a_later_run_has_left_and_what_was_set_aside()
    {
        using var temporary = new TemporaryDirectory();
        var first = new GraphBuilder();
        first.Task("a", context =>
        {
            context.AddWarning("entity 9 has no region");
            return Task.CompletedTask;
        });
        var firstB = first.Task("b", context => throw context.Fail("2 bad entities"));
        first.Task("report", _ => Task.CompletedTask).After(firstB);
        first.Task("old", context => throw context.Fail("no entities"));
        first.Task("gone", _ => Task.CompletedTask);
        var earlier = await Runner.RunAsync(first.Build(), new RunOptions { Journal = QuickJournal.New(temporary.Path, "all shards") });
        var id = earlier.Snapshot.Journal!.Id;
        var second = new GraphBuilder();
        second.Task("a", _ => Task.CompletedTask);
        var b = second.Task("b", context =>
        {
            context.AddWarning("entity 4 has a bad date");
            throw context.Fail("1 bad entity");
        });
        second.Task("report", _ => Task.CompletedTask).After(b);
        var options = new RunOptions { Journal = QuickJournal.Continue(temporary.Path, id) };

        await using var display = await DisplayRun.StartAsync(second.Build(), 100, 20, options);
        var summary = await display.EndAsync();

        summary.ShouldBe(
        [
            new string('─', 100),
            $"Run incomplete  0s · journal {id} · run 2",
            "✓ 2 succeeded (1 earlier)  ✗ 1 failed  ▲ 2 warnings",
            "",
            "Failures (1)",
            "✗ b  reported failure · 04:12:00 · ran 0s",
            "    1 bad entity",
            "",
            "Warnings (2 on 2 tasks)",
            "▲ b  1",
            "    entity 4 has a bad date",
            "▲ 1 warning on 1 task from earlier runs, not listed again",
            "",
            $"A run that continues journal {id} has 1 task left to run.",
            "1 earlier success set aside to run again:",
            "    report",
            "2 journal paths not in the graph (1 not succeeded)",
        ]);
    }

    [Test]
    public async Task An_unrecorded_run_says_so_and_gives_the_error_under_its_outcome()
    {
        using var temporary = new TemporaryDirectory();
        var builder = new GraphBuilder();
        builder.Task("load", _ => Task.CompletedTask);
        var journal = JournalWriteFailure.SettleOf("load").WithMessage("disk full").In(QuickJournal.New(temporary.Path));

        await using var display = await DisplayRun.StartAsync(builder.Build(), 60, 20, new RunOptions { Journal = journal });
        var result = display.Finish();

        display.Summary.ShouldBe(
        [
            new string('─', 60),
            $"Run unrecorded  0s · journal {result.Snapshot.Journal!.Id} · run 1",
            "    The journal could no longer be written, so it is missing some of this run: disk full",
            "✓ 1 succeeded",
        ]);
    }

    [Test]
    public async Task A_run_whose_end_alone_could_not_be_written_keeps_its_outcome_and_says_the_journal_lists_it_as_died()
    {
        using var temporary = new TemporaryDirectory();
        var builder = new GraphBuilder();
        builder.Task("load", _ => Task.CompletedTask);
        var journal = JournalWriteFailure.EndOfRun().WithMessage("disk full").In(QuickJournal.New(temporary.Path));

        await using var display = await DisplayRun.StartAsync(builder.Build(), 60, 20, new RunOptions { Journal = journal });
        var result = display.Finish();

        display.Summary.ShouldBe(
        [
            new string('─', 60),
            $"Run complete  0s · journal {result.Snapshot.Journal!.Id} · run 1",
            "    The run's end could not be written, so the journal lists this run as died: disk full",
            "✓ 1 succeeded",
        ]);
    }

    [Test]
    public async Task Each_task_with_warnings_lists_those_it_kept_and_counts_those_it_did_not()
    {
        string[] warnings = [.. Enumerable.Range(1, 103).Select(entity => $"entity {entity} has no region")];
        var builder = new GraphBuilder();
        builder.Task("load", context =>
        {
            foreach (var warning in warnings)
            {
                context.AddWarning(warning);
            }

            return Task.CompletedTask;
        });
        builder.Task("store", context =>
        {
            context.AddWarning("entity 3 has a bad date");
            return Task.CompletedTask;
        });

        await using var display = await DisplayRun.StartAsync(builder.Build(), 100, 20);
        var summary = await display.EndAsync();

        summary.ShouldBe(
        [
            new string('─', 100),
            "Run complete  0s",
            "✓ 2 succeeded  ▲ 104 warnings",
            "",
            "Warnings (104 on 2 tasks)",
            "▲ load  103",
            .. warnings.Take(100).Select(warning => $"    {warning}"),
            "    and 3 more warnings that were counted but not kept",
            "▲ store  1",
            "    entity 3 has a bad date",
        ]);
    }

    [Test]
    public async Task A_stopped_run_counts_the_tasks_it_left_and_gives_no_exit_code()
    {
        var a = new PausedBody();
        var builder = new GraphBuilder();
        var first = builder.Task("a", a.Body);
        builder.Task("b", _ => Task.CompletedTask).Requires(first);
        using var stop = new CancellationTokenSource();

        await using var display = await DisplayRun.StartAsync(builder.Build(), 60, 20, stop: stop.Token);
        await a.Started;
        await stop.CancelAsync();
        display.Handled("stop requested");
        a.Release();
        var summary = await display.EndAsync();

        summary.ShouldBe(
        [
            new string('─', 60),
            "Run stopped  0s",
            "✓ 1 succeeded  ○ 1 ready",
            "1 task was not reached",
        ]);
        summary.ShouldNotContain(line => line.Contains("exit", StringComparison.OrdinalIgnoreCase));
    }

    [Test]
    public async Task Each_failure_is_listed_in_full_in_declaration_order_with_the_roots_of_what_it_blocked()
    {
        string[] detail = [.. Enumerable.Range(1, 103).Select(entity => $"entity {entity}: bad date")];
        var check = new PausedBody();
        var builder = new GraphBuilder();
        var checkTask = builder.Task("check", async context =>
        {
            await check.Body(context);
            context.SetStatusText("checking entities\nof shard-3");
            context.SetCount(17, 40);
            throw context.Fail("103 bad entities", detail);
        });
        builder.Task("one", _ => Task.CompletedTask).Requires(checkTask);
        var store = builder.Group("store").Requires(checkTask);
        store.Task("a", _ => Task.CompletedTask);
        store.Task("b", _ => Task.CompletedTask);
        var load = builder.Task("load", _ => throw new InvalidOperationException("no entities to load"));

        await using var display = await DisplayRun.StartAsync(builder.Build(), 100, 20);
        await check.Started;
        display.Handled("load: running -> failed");
        display.Clock.Advance(TimeSpan.FromSeconds(3));
        check.Release();
        var summary = await display.EndAsync();

        var loadDetail = display.Finish().Snapshot[load.Path].Detail;
        summary.ShouldBe(
        [
            new string('─', 100),
            "Run incomplete  3s",
            "✗ 2 failed  ⊘ 3 blocked",
            "",
            "Failures (2)",
            "✗ check  reported failure · 04:12:03 · ran 3s · got to checking entities of shard-3, 17 of 40",
            "    103 bad entities",
            .. detail.Take(100).Select(line => $"    {line}"),
            "    and 3 more lines that were counted but not kept",
            "    ⊘ blocked 3 tasks: one, store (2)",
            "✗ load  unexpected failure · 04:12:00 · ran 0s",
            "    no entities to load",
            .. loadDetail.Select(line => $"    {line}"),
        ]);
    }

    [Test]
    public async Task A_stopped_run_lists_each_cancelled_task_with_its_message_and_counts_the_tasks_it_never_reached()
    {
        var load = new StoppedBody(context =>
        {
            context.SetMessage("loaded 17 entities");
            context.CancellationToken.ThrowIfCancellationRequested();
        });
        var store = new StoppedBody();
        var slow = new PausedBody();
        var builder = new GraphBuilder();
        var loadTask = builder.Task("load", load.Body);
        builder.Task("store", store.Body);
        builder.Task("slow", slow.Body);
        builder.Task("publish", _ => Task.CompletedTask).Requires(loadTask);
        builder.Task("report", _ => Task.CompletedTask).After(loadTask);
        using var stop = new CancellationTokenSource();

        await using var display = await DisplayRun.StartAsync(builder.Build(), 100, 20, stop: stop.Token);
        await load.Started;
        await store.Started;
        await slow.Started;
        display.Clock.Advance(TimeSpan.FromSeconds(2));
        await stop.CancelAsync();
        display.Handled("load: running -> cancelled");
        display.Handled("store: running -> cancelled");

        // The grace-period timer was started before the stop was published, so this ends the grace period.
        display.Clock.Advance(TimeSpan.FromSeconds(30));
        var summary = await display.EndAsync();
        slow.Release();

        summary.ShouldBe(
        [
            new string('─', 100),
            "Run stopped  32s",
            "○ 1 ready  · 1 pending  ■ 3 cancelled",
            "2 tasks were not reached",
            "",
            "Cancelled (3)",
            "■ load  loaded 17 entities",
            "■ store",
            "■ slow  still running when the grace period ended",
        ]);
    }

    [Test]
    public async Task A_cancelled_task_that_reported_progress_shows_how_far_it_got_before_its_message()
    {
        var copy = new StoppedBody(context =>
        {
            context.SetStatusText("copying entities");
            context.SetCount(17, 40);
            context.SetMessage("copied 17 entities");
            context.CancellationToken.ThrowIfCancellationRequested();
        });
        var count = new StoppedBody(context =>
        {
            context.SetCount(3, 8);
            context.CancellationToken.ThrowIfCancellationRequested();
        });
        var builder = new GraphBuilder();
        builder.Task("copy", copy.Body);
        builder.Task("count", count.Body);
        using var stop = new CancellationTokenSource();

        await using var display = await DisplayRun.StartAsync(builder.Build(), 100, 20, stop: stop.Token);
        await copy.Started;
        await count.Started;
        await stop.CancelAsync();
        display.Handled("copy: running -> cancelled");
        display.Handled("count: running -> cancelled");
        var summary = await display.EndAsync();

        summary.ShouldBe(
        [
            new string('─', 100),
            "Run stopped  0s",
            "■ 2 cancelled",
            "",
            "Cancelled (2)",
            "■ copy  got to copying entities, 17 of 40 · copied 17 entities",
            "■ count  got to 3 of 8",
        ]);
    }
}
