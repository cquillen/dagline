using Dagline.Testing;
using Dagline.TestSupport;
using Microsoft.Extensions.Time.Testing;

namespace Dagline.Tests;

/// <summary>
/// The run's token and the wait for reporters at the end of a run: the token means a stop and nothing else, and only the
/// reporter wait ends the wait (ADR 0010, ADR 0014). Each test is one scripted run, so none is repeated.
/// </summary>
public class ReporterStopTests
{
    private static readonly DateTimeOffset _runStart = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan _reporterWait = TimeSpan.FromSeconds(30);

    [Test]
    public void With_no_cancellation_the_run_waits_for_a_slow_reporter_and_never_cancels_its_token()
    {
        var clock = new FakeTimeProvider(_runStart);
        var slow = new HeldReporter("run started");
        var watching = new RecordingReporter();
        using var stop = new CancellationTokenSource();
        var run = ScriptedRun.Start(Chain(), Options(clock, slow, watching), stop.Token);

        run.Pump();
        watching.Lines[^1].ShouldBe("run ended: complete");
        var returnedWhileHeld = run.Run.Result.IsCompleted;
        slow.Release();
        var result = run.Finish(TimeSpan.Zero);

        returnedWhileHeld.ShouldBeFalse();
        result.Outcome.ShouldBe(RunOutcome.Complete);
        result.ReporterErrors.ShouldBeEmpty();
        slow.Lines.ShouldBe(watching.Lines);
        slow.Tokens.ShouldAllBe(token => !token.IsCancellationRequested);
    }

    [Test]
    public async Task A_token_cancelled_during_the_wait_for_reporters_drops_no_reporter_and_the_reporter_wait_still_ends_the_wait()
    {
        var clock = new FakeTimeProvider(_runStart);
        var stuck = new HeldReporter("prepare: ready -> running");
        var watching = new RecordingReporter();
        using var stop = new CancellationTokenSource();
        var run = ScriptedRun.Start(Chain(), Options(clock, stuck, watching), stop.Token);
        run.Pump();

        await stop.CancelAsync();
        run.Pump();
        var returnedOnTheCancellation = run.Run.Result.IsCompleted;
        clock.Advance(_reporterWait);
        var result = run.Finish(TimeSpan.Zero);

        returnedOnTheCancellation.ShouldBeFalse();
        result.Outcome.ShouldBe(RunOutcome.Complete);
        result.Snapshot.Stop.ShouldBeNull();
        watching.Lines.ShouldNotContain("stop requested");
        var error = result.ReporterErrors.ShouldHaveSingleItem();
        error.Reporter.ShouldBeSameAs(stuck);
        error.Event.ShouldBeSameAs(watching.Events[2]);
        error.Exception.ShouldBeAssignableTo<OperationCanceledException>();
        stuck.Tokens[^1].IsCancellationRequested.ShouldBeTrue();
        stuck.Lines.ShouldBe(["run started", "prepare: pending -> ready", "prepare: ready -> running"]);
    }

    [Test]
    public void A_token_cancelled_before_every_task_has_ended_is_a_stop_and_drops_no_reporter()
    {
        var clock = new FakeTimeProvider(_runStart);
        var load = new StoppedBody();
        var builder = new GraphBuilder();
        builder.Task("load", load.Body);
        var stuck = new HeldReporter("run started");
        var watching = new RecordingReporter();
        using var stop = new CancellationTokenSource();
        var run = ScriptedRun.Start(builder.Build(), Options(clock, stuck, watching), stop.Token);
        run.Pump();
        load.Started.IsCompleted.ShouldBeTrue();

        stop.Cancel();
        run.Pump();
        watching.Lines[^1].ShouldBe("run ended: stopped");
        var returnedWhileHeld = run.Run.Result.IsCompleted;
        stuck.Release();
        var result = run.Finish(TimeSpan.Zero);

        returnedWhileHeld.ShouldBeFalse();
        result.Outcome.ShouldBe(RunOutcome.Stopped);
        result.ReporterErrors.ShouldBeEmpty();
        stuck.Lines.ShouldBe(watching.Lines);
        stuck.Tokens.ShouldAllBe(token => !token.IsCancellationRequested);
    }

    [Test]
    public async Task A_token_cancelled_as_the_last_task_ends_but_taken_after_its_end_is_no_stop_and_the_run_still_waits_for_its_reporter()
    {
        var clock = new FakeTimeProvider(_runStart);
        var prepare = new PausedBody();
        var builder = new GraphBuilder();
        builder.Task("prepare", prepare.Body);
        var slow = new HeldReporter("run ended: complete");
        using var stop = new CancellationTokenSource();
        var run = ScriptedRun.Start(builder.Build(), Options(clock, slow), stop.Token);
        run.Pump();

        prepare.Release();
        run.PumpBodies();
        await stop.CancelAsync();
        run.Pump();
        var returnedWhileBusy = run.Run.Result.IsCompleted;
        slow.Release();
        var result = run.Finish(TimeSpan.Zero);

        returnedWhileBusy.ShouldBeFalse();
        result.Outcome.ShouldBe(RunOutcome.Complete);
        result.Snapshot.Stop.ShouldBeNull();
        result.ReporterErrors.ShouldBeEmpty();
        slow.Lines.ShouldNotContain("stop requested");
        slow.Lines[^1].ShouldBe("run ended: complete");
        slow.Tokens.ShouldAllBe(token => !token.IsCancellationRequested);
    }

    private static Graph Chain()
    {
        var builder = new GraphBuilder();
        var prepare = builder.Task("prepare", _ => Task.CompletedTask);
        builder.Task("publish", _ => Task.CompletedTask).Requires(prepare);
        return builder.Build();
    }

    private static RunOptions Options(FakeTimeProvider clock, params IReporter[] reporters)
        => new() { Journal = Journal.None, Reporters = reporters, TimeProvider = clock, ReporterWait = _reporterWait };

    /// <summary>
    /// For a scripted run: keeps a line and the token for every event it is handed, and holds the call for the event whose line
    /// is <paramref name="holdsOn"/> open, ignoring its token as a stuck reporter would, until the test releases it. The held call
    /// resumes on the pump that delivers to it.
    /// </summary>
    private sealed class HeldReporter(string holdsOn) : IReporter
    {
        private readonly List<string> _lines = [];
        private readonly List<CancellationToken> _tokens = [];
        private readonly TaskCompletionSource _released = new();

        public IReadOnlyList<string> Lines => _lines;

        public IReadOnlyList<CancellationToken> Tokens => _tokens;

        public void Release() => _released.TrySetResult();

        public async ValueTask OnEventAsync(RunEvent runEvent, Snapshot snapshot, CancellationToken cancellationToken)
        {
            var line = EventLine.Describe(runEvent);
            _lines.Add(line);
            _tokens.Add(cancellationToken);
            if (line == holdsOn)
            {
                await _released.Task;
            }
        }
    }
}
