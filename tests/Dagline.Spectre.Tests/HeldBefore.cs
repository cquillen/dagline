using Dagline.TestSupport;

namespace Dagline.Spectre.Tests;

/// <summary>
/// Hands events on to the reporter under test, and holds back the event whose line is <paramref name="line"/>, as
/// <see cref="EventLine.Describe"/> writes it, and every event after it, until <see cref="Release"/>: the run moves on while the
/// reporter under test falls behind. A held call ends with an <see cref="OperationCanceledException"/> once its token is cancelled,
/// as when the run drops the reporter.
/// </summary>
/// <remarks>
/// A released call resumes with no hop through the thread pool, so under a scripted run the next pump hands the held events on.
/// With <paramref name="untilCancelled"/>, the call for that event waits until its token is cancelled and nothing releases it, as a
/// reporter stuck at the end of a run would.
/// </remarks>
/// <param name="inner">The reporter under test.</param>
/// <param name="line">The line of the first event to hold back.</param>
/// <param name="untilCancelled">Whether the held call waits only on its token, and <see cref="Release"/> does nothing.</param>
internal sealed class HeldBefore(IReporter inner, string line, bool untilCancelled = false) : IReporter
{
    private readonly TaskCompletionSource _released = new();
    private bool _holding;

    /// <summary>Hands on the event held back, and every event after it, at the next pump.</summary>
    public void Release() => _released.TrySetResult();

    /// <inheritdoc />
    public async ValueTask OnEventAsync(RunEvent runEvent, Snapshot snapshot, CancellationToken cancellationToken)
    {
        _holding |= EventLine.Describe(runEvent) == line;
        if (_holding)
        {
            await (untilCancelled ? Task.Delay(Timeout.Infinite, cancellationToken) : _released.Task.WaitAsync(cancellationToken));
        }

        await inner.OnEventAsync(runEvent, snapshot, cancellationToken);
    }
}
