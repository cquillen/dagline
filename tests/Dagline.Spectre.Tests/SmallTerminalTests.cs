using Dagline.TestSupport;

namespace Dagline.Spectre.Tests;

public class SmallTerminalTests
{
    [Test]
    [Arguments(59, 24)]
    [Arguments(80, 14)]
    public async Task Below_60_columns_or_15_rows_the_frame_is_the_header_alone(int width, int height)
    {
        var work = new PausedBody();
        var builder = new GraphBuilder();
        builder.Task("work", work.Body);

        await using var display = await DisplayRun.StartAsync(builder.Build(), width, height);
        await work.Started;
        var frame = display.NextFrame();
        var screen = display.Screen;
        work.Release();
        display.Finish();

        frame.Count.ShouldBe(3);
        frame[0].ShouldStartWith("Dagline");
        frame[1].ShouldBe(new string('━', width));
        frame[2].ShouldStartWith("● 1 ");
        screen.OnAlternateScreen.ShouldBeTrue();
    }

    [Test]
    [Arguments(59, 24)]
    [Arguments(80, 14)]
    public async Task Below_60_columns_or_15_rows_a_stop_draws_no_banner(int width, int height)
    {
        var work = new PausedBody();
        using var stop = new CancellationTokenSource();
        var builder = new GraphBuilder();
        builder.Task("work", work.Body);

        await using var display = await DisplayRun.StartAsync(builder.Build(), width, height, stop: stop.Token);
        await work.Started;
        await stop.CancelAsync();
        display.Handled("stop requested");
        var frame = display.NextFrame();
        work.Release();
        display.Finish();

        frame.Count.ShouldBe(3);
        frame[0].ShouldStartWith("Dagline");
        frame[1].ShouldBe(new string('━', width));
        frame.ShouldNotContain(line => line.Contains("STOPPING", StringComparison.Ordinal));
    }

    [Test]
    [Arguments(30, "Dagline  no jo… 0%  elapsed 0s")]
    [Arguments(20, "Dagl… 0%  elapsed 0s")]
    [Arguments(16, "… 0%  elapsed 0s")]
    public async Task In_a_narrow_terminal_the_header_cuts_its_title_and_keeps_the_percentage_and_the_time(int width, string first)
    {
        var work = new PausedBody();
        var builder = new GraphBuilder();
        builder.Task("work", work.Body);

        await using var display = await DisplayRun.StartAsync(builder.Build(), width, 24);
        await work.Started;
        var frame = display.NextFrame();
        var screen = display.Screen;
        work.Release();
        display.Finish();

        frame[0].ShouldBe(first);
        screen.Overflowed.ShouldBeFalse();
    }

    [Test]
    public async Task At_60_by_15_the_panes_are_drawn()
    {
        var work = new PausedBody();
        var builder = new GraphBuilder();
        builder.Task("work", work.Body);

        await using var display = await DisplayRun.StartAsync(builder.Build(), 60, 15);
        await work.Started;
        var frame = display.NextFrame();
        work.Release();
        display.Finish();

        frame.ShouldBe(
        [
            "Dagline  no journal" + new string(' ', 27) + "0%  elapsed 0s",
            new string('━', 60),
            "● 1" + new string(' ', 49) + "cap 1/16",
            "── Groups " + new string('─', 50),
            "● work 0/1",
            "── Working (1) " + new string('─', 45),
            "● work" + new string(' ', 52) + "0s",
        ]);
    }
}
