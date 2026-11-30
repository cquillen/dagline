namespace Dagline;

/// <summary>
/// Who asked for a stop, as <see cref="StopRequested.By"/> and <see cref="StopState.By"/> give it. Why the run was stopped is
/// <see cref="StopState.Reason"/>.
/// </summary>
public enum StopRequester
{
    /// <summary>
    /// The app: it called <see cref="Run.Stop"/> or cancelled the <see cref="CancellationToken"/> it passed to
    /// <see cref="Runner.Start"/> or <see cref="Runner.RunAsync"/>.
    /// </summary>
    App,

    /// <summary>Dagline itself. Why it stopped the run is <see cref="StopState.Reason"/>.</summary>
    Dagline,
}
