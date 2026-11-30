using Dagline.TestSupport;

namespace Dagline.Spectre.Tests;

/// <summary>
/// A task body that begins waiting with the text <paramref name="text"/>, then pauses until the test releases it, so that a frame
/// test can show a waiting task: <c>var job = new WaitingBody("job 17"); builder.Task("poll", job.Body);</c>, then
/// <c>display.Handled("waiting poll: job 17")</c> and <c>job.Release()</c>. Use one for one task in one run.
/// </summary>
/// <param name="text">The waiting text the body begins waiting with.</param>
/// <param name="status">A status text the body sets just before it begins waiting, or <see langword="null"/> to set none.</param>
/// <param name="beginsAtOnce">
/// Whether the body begins waiting as soon as it starts. Otherwise it is working, with nothing set, until <see cref="Begin"/>.
/// </param>
internal sealed class WaitingBody(string text, string? status = null, bool beginsAtOnce = true)
{
    private readonly TaskCompletionSource _begin = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// The paused body the task waits in, which starts once the task has begun waiting: a test that starts and releases several
    /// bodies together awaits its <see cref="PausedBody.Started"/> and calls its <see cref="PausedBody.Release"/> with the others.
    /// </summary>
    public PausedBody Paused { get; } = new();

    /// <summary>Lets a body that does not begin at once begin waiting. It does so at the run's next pump.</summary>
    public void Begin() => _begin.TrySetResult();

    /// <summary>Lets the body end, its task succeeding, beginning first if it has not begun.</summary>
    public void Release()
    {
        Begin();
        Paused.Release();
    }

    /// <summary>The body to give to the builder.</summary>
    public async Task Body(TaskContext context)
    {
        if (!beginsAtOnce)
        {
            await _begin.Task;
        }

        if (status is not null)
        {
            context.SetStatusText(status);
        }

        using var wait = context.BeginWaiting(text);
        await Paused.Body(context);
    }
}
