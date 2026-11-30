using Dagline.Testing;
using Dagline.TestSupport;

namespace Dagline.Tests;

public class JournalHoldingTests
{
    [Test]
    public async Task A_second_run_on_a_journal_a_paused_run_holds_throws_before_any_run_exists()
    {
        using var temporary = new TemporaryDirectory();
        var load = new PausedBody();
        var builder = new GraphBuilder();
        builder.Task("load", load.Body);
        var graph = builder.Build();
        var holding = ScriptedRun.Start(graph, new RunOptions { Journal = QuickJournal.New(temporary.Path) });
        holding.Pump();
        var id = holding.Run.Current.Journal!.Id;
        var reporter = new RecordingReporter();

        var thrown = await Should.ThrowAsync<JournalInUseException>(() => Runner.RunAsync(
            graph,
            new RunOptions { Journal = QuickJournal.Continue(temporary.Path, id), Reporters = [reporter] }));

        reporter.Events.ShouldBeEmpty();
        (thrown.Id, thrown.Directory).ShouldBe((id, temporary.Path));
        load.Release();
        holding.Pump();
        holding.Finish(TimeSpan.Zero);
    }

    [Test]
    public async Task The_options_are_checked_before_the_lock()
    {
        using var temporary = new TemporaryDirectory();
        var load = new PausedBody();
        var builder = new GraphBuilder();
        builder.Task("load", load.Body);
        var graph = builder.Build();
        var holding = ScriptedRun.Start(graph, new RunOptions { Journal = QuickJournal.New(temporary.Path) });
        holding.Pump();
        var id = holding.Run.Current.Journal!.Id;

        await Should.ThrowAsync<RunConfigurationException>(() => Runner.RunAsync(
            graph,
            new RunOptions { Journal = QuickJournal.Continue(temporary.Path, id), MaxRunningTasks = 0 }));

        load.Release();
        holding.Pump();
        holding.Finish(TimeSpan.Zero);
    }

    [Test]
    [Arguments(RunOutcome.Complete)]
    [Arguments(RunOutcome.Incomplete)]
    [Arguments(RunOutcome.Stopped)]
    public async Task A_run_lets_go_of_its_journal_when_it_ends_however_it_ends(RunOutcome outcome)
    {
        using var temporary = new TemporaryDirectory();
        using var stop = new CancellationTokenSource();
        var builder = new GraphBuilder();
        builder.Task("load", _ => outcome switch
        {
            RunOutcome.Incomplete => throw new InvalidOperationException("load failed"),
            _ => Task.CompletedTask,
        });
        var graph = builder.Build();
        if (outcome is RunOutcome.Stopped)
        {
            await stop.CancelAsync();
        }

        var first = await Runner.RunAsync(graph, new RunOptions { Journal = QuickJournal.New(temporary.Path) }, cancellationToken: stop.Token);
        first.Outcome.ShouldBe(outcome);
        var id = first.Snapshot.Journal!.Id;

        var second = await Runner.RunAsync(graph, new RunOptions { Journal = QuickJournal.Continue(temporary.Path, id) });
        second.Snapshot.Journal!.Run.ShouldBe(2);
        await Journals.DeleteAsync(temporary.Path, id);
    }

    [Test]
    public async Task A_lock_file_left_behind_without_a_holder_stops_nothing()
    {
        using var temporary = new TemporaryDirectory();
        var builder = new GraphBuilder();
        builder.Task("load", _ => Task.CompletedTask);
        var graph = builder.Build();
        var first = await Runner.RunAsync(graph, new RunOptions { Journal = QuickJournal.New(temporary.Path) });
        var id = first.Snapshot.Journal!.Id;
        File.Exists(temporary.Combine($"{id}.lock")).ShouldBeTrue();

        await Runner.RunAsync(graph, new RunOptions { Journal = QuickJournal.Continue(temporary.Path, id) });
        var listed = await Journals.ListAsync(temporary.Path);
        await Journals.DeleteAsync(temporary.Path, id);

        listed.Journals.Single().Ending.ShouldBe(JournalEnding.Complete);
        Directory.GetFiles(temporary.Path).ShouldBeEmpty();
    }

    [Test]
    public async Task A_journal_that_cannot_be_created_throws_before_any_run_exists()
    {
        using var temporary = new TemporaryDirectory();
        var notADirectory = temporary.Combine("file");
        await File.WriteAllTextAsync(notADirectory, "not a directory");
        var builder = new GraphBuilder();
        builder.Task("load", _ => Task.CompletedTask);
        var reporter = new RecordingReporter();

        var thrown = await Should.ThrowAsync<JournalAccessException>(() => Runner.RunAsync(
            builder.Build(),
            new RunOptions { Journal = QuickJournal.New(notADirectory), Reporters = [reporter] }));

        reporter.Events.ShouldBeEmpty();
        thrown.Directory.ShouldBe(notADirectory);
        thrown.Id.ShouldBeNull();
        thrown.Message.ShouldStartWith($"The journal directory '{notADirectory}' cannot be created: ");
    }

    [Test]
    public async Task A_journal_whose_lock_file_cannot_be_opened_throws_carrying_its_id_and_directory()
    {
        using var temporary = new TemporaryDirectory();
        var builder = new GraphBuilder();
        builder.Task("load", _ => Task.CompletedTask);
        var graph = builder.Build();
        var first = await Runner.RunAsync(graph, new RunOptions { Journal = QuickJournal.New(temporary.Path) });
        var id = first.Snapshot.Journal!.Id;
        File.Delete(temporary.Combine($"{id}.lock"));
        Directory.CreateDirectory(temporary.Combine($"{id}.lock"));

        var thrown = await Should.ThrowAsync<JournalAccessException>(() => Runner.RunAsync(
            graph,
            new RunOptions { Journal = QuickJournal.Continue(temporary.Path, id) }));

        (thrown.Id, thrown.Directory).ShouldBe((id, temporary.Path));
        thrown.Message.ShouldStartWith($"The lock file '{temporary.Combine($"{id}.lock")}' of the journal '{id}' cannot be opened or created: ");
    }

    [Test]
    public async Task A_file_with_an_unknown_version_throws_carrying_the_version()
    {
        using var temporary = new TemporaryDirectory();
        var builder = new GraphBuilder();
        builder.Task("load", _ => Task.CompletedTask);
        var graph = builder.Build();
        var first = await Runner.RunAsync(graph, new RunOptions { Journal = QuickJournal.New(temporary.Path) });
        var id = first.Snapshot.Journal!.Id;
        var file = temporary.Combine($"{id}.journal");
        await File.WriteAllTextAsync(file, (await File.ReadAllTextAsync(file)).Replace("\"version\":1", "\"version\":2", StringComparison.Ordinal));
        var reporter = new RecordingReporter();

        var thrown = await Should.ThrowAsync<JournalFormatException>(() => Runner.RunAsync(
            graph,
            new RunOptions { Journal = QuickJournal.Continue(temporary.Path, id), Reporters = [reporter] }));

        thrown.Version.ShouldBe(2);
        reporter.Events.ShouldBeEmpty();
    }

    [Test]
    public async Task A_file_that_is_not_a_journal_throws_with_no_version()
    {
        using var temporary = new TemporaryDirectory();
        const string id = "20261111T041200Z-a3f9c2";
        await File.WriteAllTextAsync(temporary.Combine($"{id}.journal"), "a shopping list\n");
        var builder = new GraphBuilder();
        builder.Task("load", _ => Task.CompletedTask);
        var reporter = new RecordingReporter();

        var thrown = await Should.ThrowAsync<JournalFormatException>(() => Runner.RunAsync(
            builder.Build(),
            new RunOptions { Journal = QuickJournal.Continue(temporary.Path, id), Reporters = [reporter] }));

        thrown.Version.ShouldBeNull();
        reporter.Events.ShouldBeEmpty();
    }

    [Test]
    public async Task A_journal_with_an_unreadable_line_before_the_last_throws_carrying_the_version()
    {
        using var temporary = new TemporaryDirectory();
        var builder = new GraphBuilder();
        builder.Task("load", _ => Task.CompletedTask);
        var graph = builder.Build();
        var first = await Runner.RunAsync(graph, new RunOptions { Journal = QuickJournal.New(temporary.Path) });
        var id = first.Snapshot.Journal!.Id;
        var file = temporary.Combine($"{id}.journal");
        var lines = (await File.ReadAllTextAsync(file)).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        lines[1] = "{ not an entry";
        await File.WriteAllTextAsync(file, string.Join('\n', lines) + "\n");

        var thrown = await Should.ThrowAsync<JournalFormatException>(() => Runner.RunAsync(
            graph,
            new RunOptions { Journal = QuickJournal.Continue(temporary.Path, id) }));

        thrown.Version.ShouldBe(1);
    }

    [Test]
    [Arguments("\"Unrecorded\"")]
    [Arguments("99")]
    public async Task A_journal_whose_run_ended_with_an_outcome_no_run_records_throws_carrying_the_version(string outcome)
    {
        using var temporary = new TemporaryDirectory();
        var builder = new GraphBuilder();
        builder.Task("load", _ => Task.CompletedTask);
        var graph = builder.Build();
        var first = await Runner.RunAsync(graph, new RunOptions { Journal = QuickJournal.New(temporary.Path) });
        var id = first.Snapshot.Journal!.Id;
        var file = temporary.Combine($"{id}.journal");
        var written = await File.ReadAllTextAsync(file);
        written.ShouldContain("\"outcome\":\"Complete\"");
        await File.WriteAllTextAsync(file, written.Replace("\"outcome\":\"Complete\"", $"\"outcome\":{outcome}", StringComparison.Ordinal));

        var thrown = await Should.ThrowAsync<JournalFormatException>(() => Runner.RunAsync(
            graph,
            new RunOptions { Journal = QuickJournal.Continue(temporary.Path, id) }));

        thrown.Version.ShouldBe(1);
    }

    [Test]
    public async Task A_journal_with_an_entry_missing_its_path_throws_on_continuing_and_is_listed_unreadable()
    {
        using var temporary = new TemporaryDirectory();
        var builder = new GraphBuilder();
        builder.Task("load", _ => Task.CompletedTask);
        var graph = builder.Build();
        var first = await Runner.RunAsync(graph, new RunOptions { Journal = QuickJournal.New(temporary.Path) });
        var id = first.Snapshot.Journal!.Id;
        await File.AppendAllTextAsync(temporary.Combine($"{id}.journal"), "{\"entry\":\"taskStarted\"}\n");

        var thrown = await Should.ThrowAsync<JournalFormatException>(() => Runner.RunAsync(
            graph,
            new RunOptions { Journal = QuickJournal.Continue(temporary.Path, id) }));
        var listed = await Journals.ListAsync(temporary.Path);

        thrown.Version.ShouldBe(1);
        listed.Journals.ShouldBeEmpty();
        listed.Unreadable.ShouldHaveSingleItem().Exception.ShouldBeOfType<JournalFormatException>().Version.ShouldBe(1);
    }

    [Test]
    public async Task A_journal_saved_with_a_byte_order_mark_keeps_every_entry_through_later_runs()
    {
        using var temporary = new TemporaryDirectory();
        var fail = true;
        var builder = new GraphBuilder();
        var load = builder.Task("load", _ => Task.CompletedTask);
        var publish = builder.Task("publish", context => fail ? throw context.Fail("not yet") : Task.CompletedTask).Requires(load);
        var graph = builder.Build();
        var first = await Runner.RunAsync(graph, new RunOptions { Journal = QuickJournal.New(temporary.Path) });
        var id = first.Snapshot.Journal!.Id;
        var file = temporary.Combine($"{id}.journal");
        await File.WriteAllBytesAsync(file, [0xEF, 0xBB, 0xBF, .. await File.ReadAllBytesAsync(file)]);

        var second = await Runner.RunAsync(graph, new RunOptions { Journal = QuickJournal.Continue(temporary.Path, id) });
        fail = false;
        var third = await Runner.RunAsync(graph, new RunOptions { Journal = QuickJournal.Continue(temporary.Path, id) });

        second.Snapshot[load.Path].IsEarlierSuccess.ShouldBeTrue();
        second.Snapshot[publish.Path].Status.ShouldBe(NodeStatus.Failed);
        third.Outcome.ShouldBe(RunOutcome.Complete);
        third.Snapshot[load.Path].IsEarlierSuccess.ShouldBeTrue();
        third.Snapshot[publish.Path].IsEarlierSuccess.ShouldBeFalse();
        third.Snapshot.Journal!.Run.ShouldBe(3);
    }
}
