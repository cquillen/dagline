using Dagline.TestSupport;

namespace Dagline.Spectre.Tests;

public class DrawingTests
{
    [Test]
    public async Task The_display_takes_the_alternate_screen_for_the_run_and_leaves_the_summary_on_the_ordinary_screen()
    {
        var work = new PausedBody();
        var builder = new GraphBuilder();
        builder.Task("work", work.Body);

        await using var display = await DisplayRun.StartAsync(builder.Build(), 80, 24);
        var during = display.Screen;
        work.Release();
        display.Finish();
        var after = display.Screen;

        during.OnAlternateScreen.ShouldBeTrue();
        during.CursorVisible.ShouldBeFalse();
        during.Frames.ShouldBe(1);
        during.Frame[0].ShouldStartWith("Dagline");
        during.Ordinary.ShouldBeEmpty();
        after.OnAlternateScreen.ShouldBeFalse();
        after.CursorVisible.ShouldBeTrue();
        after.Modes.ShouldBe(["?1049h", "?25l", "?1049l", "?25h"]);
        after.Ordinary.ShouldContain(line => line.StartsWith("Run complete", StringComparison.Ordinal));
    }

    [Test]
    public async Task A_frame_is_drawn_for_each_redraw_interval_and_none_after_the_run_ends()
    {
        var work = new PausedBody();
        var builder = new GraphBuilder();
        builder.Task("work", work.Body);

        await using var display = await DisplayRun.StartAsync(builder.Build(), 80, 24);
        await work.Started;
        display.Clock.Advance(DisplayRun.RedrawInterval);
        var afterOne = display.Screen.Frames;
        display.Clock.Advance(DisplayRun.RedrawInterval);
        display.Clock.Advance(DisplayRun.RedrawInterval);
        var afterThree = display.Screen.Frames;
        work.Release();
        display.Finish();
        var written = display.Console.Output.Length;
        display.Clock.Advance(DisplayRun.RedrawInterval * 8);

        afterOne.ShouldBe(2);
        afterThree.ShouldBe(4);
        display.Console.Output.Length.ShouldBe(written);
    }

    [Test]
    public async Task A_frame_shows_a_change_that_the_display_has_not_yet_been_handed_as_an_event()
    {
        var builder = new GraphBuilder();
        builder.Task("work", _ => Task.CompletedTask);

        await using var display = await DisplayRun.StartAsync(builder.Build(), 80, 24, holdBefore: "work: pending -> ready");
        var first = display.LastFrame;
        var frame = display.NextFrame();

        display.ReleaseHeld();
        display.Finish();

        first[0].ShouldContain(" 0%");
        frame[0].ShouldContain("100%");
        frame[2].ShouldStartWith("✓ 1 ");
    }

    [Test]
    public async Task A_console_resized_between_frames_gets_a_frame_at_the_new_size()
    {
        var work = new PausedBody();
        var builder = new GraphBuilder();
        builder.Task("work", work.Body);

        await using var display = await DisplayRun.StartAsync(builder.Build(), 80, 24);
        await work.Started;
        var wide = display.NextFrame();
        display.Resize(40, 2);
        var narrow = display.NextFrame();
        var screen = display.Screen;
        work.Release();
        display.Finish();

        wide[1].Length.ShouldBe(80);
        narrow.Count.ShouldBe(2);
        narrow[1].Length.ShouldBe(40);
        screen.Overflowed.ShouldBeFalse();
    }

    [Test]
    public async Task A_console_resized_larger_gets_a_frame_at_the_new_size()
    {
        // More tasks than a 24-line frame can list, so the height the frame takes shows the size it was drawn at.
        var bodies = Enumerable.Range(0, 13).Select(_ => new PausedBody()).ToArray();
        var builder = new GraphBuilder();
        for (var i = 0; i < bodies.Length; i++)
        {
            builder.Task($"t{i + 1}", bodies[i].Body);
        }

        await using var display = await DisplayRun.StartAsync(builder.Build(), 80, 24);
        foreach (var body in bodies)
        {
            await body.Started;
        }

        var first = display.NextFrame();
        display.Resize(40, 10);
        display.NextFrame();
        display.Resize(120, 30);
        var larger = display.NextFrame();
        var screen = display.Screen;
        foreach (var body in bodies)
        {
            body.Release();
        }

        display.Finish();

        first.Count.ShouldBe(24);
        larger.Count.ShouldBe(30);
        larger.ShouldAllBe(line => line.Length <= 120);
        larger[1].ShouldBe(new string('━', 120));
        screen.Overflowed.ShouldBeFalse();
    }

    [Test]
    [Arguments(100, 32)]
    [Arguments(60, 15)]
    [Arguments(20, 3)]
    [Arguments(12, 2)]
    [Arguments(1, 1)]
    public async Task No_line_of_a_frame_is_wider_than_the_console_and_no_frame_is_taller(int width, int height)
    {
        var working = new PausedBody();
        var builder = new GraphBuilder();
        var group = builder.Group("validate").Title("a long description of the group");
        group.Task("first", working.Body);
        group.Task("second", _ => Task.CompletedTask).Requires(group.Task("third", _ => throw new InvalidOperationException("no")));
        builder.Task("later", _ => Task.CompletedTask).After(group);
        var options = new RunOptions { Journal = Journal.None, MaxRunningTasks = 96 };

        await using var display = await DisplayRun.StartAsync(builder.Build(), width, height, options);
        display.Handled("validate/second: pending -> blocked");
        var frame = display.NextFrame();
        var screen = display.Screen;
        working.Release();
        display.Finish();

        frame.Count.ShouldBeLessThanOrEqualTo(height);
        frame.ShouldAllBe(line => line.Length <= width);
        screen.Overflowed.ShouldBeFalse();
    }
}
