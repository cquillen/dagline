using System.Runtime.InteropServices;

namespace Dagline;

/// <summary>
/// The console's cancel key and SIGTERM, hooked to a <see cref="Run"/>, so that each Ctrl+C takes the run one step on, from a
/// drain to a stop, and a termination request from the operating system stops it. Hook it once the run has started, and dispose it
/// when the run has ended.
/// </summary>
/// <remarks>
/// <para>
/// Dagline hooks nothing unless the app calls <see cref="Hook"/>. This type is the one place in the core package that touches
/// the console, and it only listens: it writes nothing. It hooks a run that exists: before that, Ctrl+C ends the process as the
/// operating system would, and nothing has started that a drain could let finish.
/// </para>
/// <para>
/// The hook escalates one step from where the run is. A Ctrl+C on a run with no drain applied asks it to drain, as
/// <see cref="Run.Drain"/> does: the run starts nothing more and lets its running tasks finish. A Ctrl+C on a run with a drain
/// applied, whoever asked for it, the hook or the app through <see cref="Run.Drain"/>, asks it to stop, as <see cref="Run.Stop"/>
/// does: its running tasks are signalled and it waits for them for at most its grace period. So two presses on an undrained run
/// drain and then stop it, and one press on a run the app has drained stops it. A SIGTERM stops the run whether or not a drain
/// came first, since a process manager kills the process soon after sending it. Each of these is swallowed, so the process lives
/// on and the run returns its result as usual. Each only posts to the run, so none of the run's work happens on the console's
/// handler thread.
/// </para>
/// <para>
/// Where the run is comes from its <see cref="Run.Current"/> snapshot, <see cref="Snapshot.Drain"/> and
/// <see cref="Snapshot.Stop"/>, together with what the hook itself has asked for. A drain or stop the hook asked for counts at
/// once, before the run has applied it, so two quick presses still drain and then stop. One the app asked for counts once the run
/// has applied it, which is very soon after the app's call.
/// </para>
/// <para>
/// Once a stop is applied, whoever asked for it, the hook, the app through <see cref="Run.Stop"/> or the cancellation of the
/// run's token, or Dagline itself after a journal write failed (<see cref="StopReason.JournalWriteFailed"/>), a further Ctrl+C or
/// SIGTERM asks nothing more and is not swallowed, so the operating system ends the process as it would with no hook at all. This
/// holds for a stop the hook did not ask for too: a press on a run the app stopped, or that Dagline stopped, goes to the
/// operating system. This is the way out of an app that hangs, even after a stop. A process ended this way leaves its journal as
/// a killed process does, and a display gets no chance to restore the terminal.
/// </para>
/// <para>
/// The hook listens to the console's cancel key event, <see cref="Console.CancelKeyPress"/>, and to SIGTERM through
/// <see cref="PosixSignalRegistration"/>, and nothing else: no other key and no other process signal. There is no option to
/// leave SIGTERM unhooked. Of the cancel key event it handles Ctrl+C alone. Ctrl+Break, which raises the same event, is left
/// as it is: it is not swallowed and asks nothing, so it ends the process as it would with no hook. On
/// Windows, .NET raises SIGTERM for a shutdown or logoff, and Windows ends the process after a short while however the signal
/// is handled. On a platform where .NET cannot hook SIGTERM, the hook listens to Ctrl+C alone.
/// </para>
/// <para>
/// An app with a trigger of its own, such as a file appearing or a timer, needs no hook: it calls <see cref="Run.Drain"/> or
/// <see cref="Run.Stop"/> itself, or cancels the token it gave the run.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var run = Runner.Start(graph, options);
/// using var console = ConsoleStop.Hook(run);
/// var result = await run.Result;
/// return result.Outcome.ToExitCode();
/// </code>
/// </example>
public sealed class ConsoleStop : IDisposable
{
    private readonly Run _run;
    private readonly Lock _gate = new();

    private bool _drained;
    private bool _stopped;
    private bool _disposed;
    private PosixSignalRegistration? _terminate;

    private ConsoleStop(Run run)
    {
        _run = run;
    }

    /// <summary>Hooks the console's cancel key and SIGTERM to <paramref name="run"/>.</summary>
    /// <param name="run">The run that a Ctrl+C drains, or stops once it has a drain applied, and that a SIGTERM stops.</param>
    /// <returns>The hook, hooked until it is disposed.</returns>
    /// <remarks>
    /// Each call makes a new hook. Two hooked at once would each act on every Ctrl+C and SIGTERM, so one press would drain the
    /// run through one hook and stop it through the other: hook one at a time. A hook
    /// left in place once its run has ended still swallows the presses it would act on, which then change nothing.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="run"/> is <see langword="null"/>.</exception>
    public static ConsoleStop Hook(Run run)
    {
        ArgumentNullException.ThrowIfNull(run);

        var stop = new ConsoleStop(run);
#pragma warning disable RS0030 // The one exception to the core's console ban: listening for the cancel key writes nothing.
        Console.CancelKeyPress += stop.OnCancelKeyPress;
#pragma warning restore RS0030
        stop._terminate = TryHookTerminate(stop.OnTerminate);
        return stop;
    }

    /// <summary>
    /// Unhooks the console's cancel key and SIGTERM. Either one after that is the app's own business again, and with nothing else
    /// hooked it ends the process. The run is not changed. Disposing a second time does nothing.
    /// </summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

#pragma warning disable RS0030 // Unhooks what Hook hooked.
        Console.CancelKeyPress -= OnCancelKeyPress;
#pragma warning restore RS0030
        _terminate?.Dispose();
    }

    private static PosixSignalRegistration? TryHookTerminate(Action<PosixSignalContext> handler)
    {
        try
        {
            return PosixSignalRegistration.Create(PosixSignal.SIGTERM, handler);
        }
        catch (PlatformNotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// A console stop of <paramref name="run"/> hooked to nothing, for the shared test support alone, which applies its presses itself.
    /// </summary>
    internal static ConsoleStop Unhooked(Run run) => new(run);

    /// <summary>Applies a Ctrl+C: it drains a run with no drain applied, and stops one with a drain applied.</summary>
    /// <returns>Whether it is swallowed: whether it drained or stopped, rather than finding the hook no longer listening.</returns>
    internal bool CtrlCPressed()
    {
        lock (_gate)
        {
            if (!IsListening)
            {
                return false;
            }

            if (IsDrained)
            {
                StopTheRun();
            }
            else
            {
                _drained = true;
                _run.Drain();
            }

            return true;
        }
    }

    /// <summary>Applies a SIGTERM: stops the run, whether or not a drain came first.</summary>
    /// <returns>Whether it is swallowed: whether it stopped, rather than finding the hook no longer listening.</returns>
    internal bool SigtermReceived()
    {
        lock (_gate)
        {
            if (!IsListening)
            {
                return false;
            }

            StopTheRun();
            return true;
        }
    }

    // Read under the gate, so that a press racing Dispose is either applied or left to the operating system, never both.
    // The hook's own requests count before the run has applied them, so that two quick presses still drain then stop.
    private bool IsListening => !_disposed && !_stopped && _run.Current.Stop is null;

    private bool IsDrained => _drained || _run.Current.Drain is not null;

    private void OnCancelKeyPress(object? sender, ConsoleCancelEventArgs pressed)
    {
        if (pressed.SpecialKey == ConsoleSpecialKey.ControlC && CtrlCPressed())
        {
            pressed.Cancel = true;
        }
    }

    private void OnTerminate(PosixSignalContext received)
    {
        if (SigtermReceived())
        {
            received.Cancel = true;
        }
    }

    private void StopTheRun()
    {
        _stopped = true;
        _run.Stop();
    }
}
