using Dagline.TestSupport;

namespace Dagline.Spectre.Tests;

public class StopBannerTests
{
    [Test]
    public async Task After_a_stop_a_banner_under_the_header_counts_down_the_grace_period()
    {
        var a = new PausedBody();
        var b = new PausedBody();
        using var stop = new CancellationTokenSource();
        var builder = new GraphBuilder();
        builder.Task("a", a.Body);
        builder.Task("b", b.Body);
        builder.Task("c", _ => Task.CompletedTask);

        await using var display = await DisplayRun.StartAsync(builder.Build(), 100, 24, stop: stop.Token);
        await a.Started;
        await b.Started;
        display.Handled("c: running -> succeeded");
        var before = display.NextFrame();
        await stop.CancelAsync();
        display.Handled("stop requested");
        var stopped = display.NextFrame();
        display.Clock.Advance(TimeSpan.FromSeconds(4) - (DisplayRun.RedrawInterval * 2));
        var later = display.NextFrame();
        a.Release();
        b.Release();
        display.Finish();

        before.ShouldNotContain(line => line.Contains("STOPPING", StringComparison.Ordinal));
        stopped.Take(4).ShouldBe(
        [
            Pinned("Dagline  no journal", "33%  elapsed 0s", 100),
            new string('━', 100),
            Pinned("✓ 1  ● 2", "cap 2/16", 100),
            " STOPPING  waiting for 2 running tasks to end · 29s left",
        ]);
        later[3].ShouldBe(" STOPPING  waiting for 2 running tasks to end · 26s left");
    }

    [Test]
    public async Task After_a_drain_a_banner_says_the_running_tasks_are_finishing_and_a_stop_after_it_replaces_it()
    {
        var a = new PausedBody();
        var b = new PausedBody();
        using var stop = new CancellationTokenSource();
        var builder = new GraphBuilder();
        builder.Task("a", a.Body);
        builder.Task("b", b.Body);
        builder.Task("c", _ => Task.CompletedTask);

        await using var display = await DisplayRun.StartAsync(builder.Build(), 100, 24, stop: stop.Token);
        await a.Started;
        await b.Started;
        display.Handled("c: running -> succeeded");
        var before = display.NextFrame();
        display.Drain();
        display.Handled("drain requested");
        var draining = display.NextFrame();
        a.Release();
        display.Handled("a: running -> succeeded");
        var oneLeft = display.NextFrame();
        await stop.CancelAsync();
        display.Handled("stop requested");
        var stopping = display.NextFrame();
        b.Release();
        display.Finish();

        before.ShouldNotContain(line => line.Contains("DRAINING", StringComparison.Ordinal));
        draining[3].ShouldBe(" DRAINING  letting 2 running tasks finish · Ctrl+C to stop");
        oneLeft[3].ShouldBe(" DRAINING  letting 1 running task finish · Ctrl+C to stop");
        stopping[3].ShouldStartWith(" STOPPING  waiting for 1 running task to end · ");
        stopping.ShouldNotContain(line => line.Contains("DRAINING", StringComparison.Ordinal));
    }

    [Test]
    public async Task An_unlimited_grace_period_has_no_time_left_and_one_running_task_is_counted_as_one()
    {
        var a = new PausedBody();
        using var stop = new CancellationTokenSource();
        var builder = new GraphBuilder();
        builder.Task("a", a.Body);
        var options = new RunOptions { Journal = Journal.None, GracePeriod = Timeout.InfiniteTimeSpan };

        await using var display = await DisplayRun.StartAsync(builder.Build(), 100, 24, options, stop: stop.Token);
        await a.Started;
        await stop.CancelAsync();
        display.Handled("stop requested");
        display.Clock.Advance(TimeSpan.FromMinutes(1));
        var frame = display.NextFrame();
        a.Release();
        display.Finish();

        frame[3].ShouldBe(" STOPPING  waiting for 1 running task to end");
    }

    [Test]
    public async Task On_a_narrow_terminal_the_drain_banner_cuts_what_the_run_is_waiting_for_and_keeps_what_Ctrl_C_does()
    {
        // At the least width the frame draws, the banner is cut only once the count of running tasks has four digits.
        const int tasks = 1_000;
        var started = 0;
        var allStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var builder = new GraphBuilder();
        for (var i = 0; i < tasks; i++)
        {
            builder.Task($"t{i}", async _ =>
            {
                if (Interlocked.Increment(ref started) == tasks)
                {
                    allStarted.TrySetResult();
                }

                await release.Task;
            });
        }

        await using var display = await DisplayRun.StartAsync(builder.Build(), 60, 15, new RunOptions { Journal = Journal.None, MaxRunningTasks = tasks });
        await allStarted.Task;
        display.Drain();
        display.Handled("drain requested");
        var frame = display.NextFrame();
        var overflowed = display.Screen.Overflowed;
        release.TrySetResult();
        display.Finish();

        overflowed.ShouldBeFalse();
        frame[3].ShouldBe(" DRAINING  letting 1,000 running tasks fin… · Ctrl+C to stop");
    }

    [Test]
    public async Task A_stop_Dagline_asked_for_after_a_journal_write_failed_says_the_journal_could_not_be_written()
    {
        using var temporary = new TemporaryDirectory();
        var b = new PausedBody();
        var builder = new GraphBuilder();
        builder.Task("a", _ => Task.CompletedTask);
        builder.Task("b", b.Body);
        var journal = JournalWriteFailure.SettleOf("a").In(QuickJournal.New(temporary.Path));

        await using var display = await DisplayRun.StartAsync(builder.Build(), 100, 24, new RunOptions { Journal = journal });
        await b.Started;
        display.Handled("stop requested");
        var frame = display.NextFrame();
        b.Release();
        display.Finish();

        frame[3].ShouldBe(" STOPPING  the journal could not be written · waiting for 1 running task to end · 29s left");
    }

    /// <summary><paramref name="left"/> at the start of a line <paramref name="width"/> cells wide and <paramref name="right"/> at its end.</summary>
    private static string Pinned(string left, string right, int width) => left + new string(' ', width - left.Length - right.Length) + right;
}
