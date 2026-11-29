namespace Dagline;

/// <summary>
/// Why a run was stopped, as <see cref="StopState.Reason"/> gives it. A reporter reads the reason from here rather than inferring it
/// from who asked: <see cref="StopState.By"/> says who, and this says why.
/// </summary>
public enum StopReason
{
    /// <summary>
    /// The app asked: it called <see cref="Run.Stop"/> or cancelled the <see cref="CancellationToken"/> it passed to
    /// <see cref="Runner.Start"/> or <see cref="Runner.RunAsync"/>, before the run started or while it ran. The stop's
    /// <see cref="StopState.By"/> is <see cref="StopRequester.App"/>.
    /// </summary>
    AppAsked,

    /// <summary>
    /// A write to the run's journal failed, and Dagline stopped the run itself so that nothing starts that could not be recorded.
    /// The stop's <see cref="StopState.By"/> is <see cref="StopRequester.Dagline"/>. A write that fails once a stop has been applied
    /// applies no second stop, so a stop the app asked for keeps <see cref="AppAsked"/> however the journal fares after it.
    /// </summary>
    JournalWriteFailed,
}
