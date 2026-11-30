namespace Dagline;

/// <summary>What one run takes from its options once they have been checked against the graph.</summary>
/// <param name="Sizes">The sizes of the max running tasks and of each limit the graph names.</param>
/// <param name="GracePeriod">
/// How long the run waits for its running tasks after a stop: zero or more, or <see cref="Timeout.InfiniteTimeSpan"/>.
/// </param>
/// <param name="TimeProvider">The clock of the run.</param>
internal sealed record RunSettings(LimitSizes Sizes, TimeSpan GracePeriod, TimeProvider TimeProvider)
{
    /// <summary>
    /// How long the run waits for its reporters once its end is queued for them: zero or more, or
    /// <see cref="Timeout.InfiniteTimeSpan"/>.
    /// </summary>
    public TimeSpan ReporterWait { get; init; }

    /// <summary>The name of the user the run runs as, which the run-started entry records; empty unless set.</summary>
    public string User { get; init; } = "";

    /// <summary>The name of the machine the run runs on, which the run-started entry records; empty unless set.</summary>
    public string Machine { get; init; } = "";

    /// <summary>
    /// Checks the options of a run of <paramref name="graph"/> and reads its settings from them. This is the one place
    /// the options are checked: every problem found is gathered into one exception.
    /// </summary>
    /// <exception cref="RunConfigurationException">
    /// The max running tasks or a size is below 1, the graph names a limit that has no size, or the grace period or the reporter wait is not allowed.
    /// </exception>
    public static RunSettings From(Graph graph, RunOptions options)
    {
        List<string> problems = [.. LimitSizes.ProblemsWith(graph, options)];
        if (GracePeriodRules.ProblemWith(options.GracePeriod) is { } gracePeriodProblem)
        {
            problems.Add(gracePeriodProblem);
        }

        if (ClockWaitRules.ProblemWith("The reporter wait", options.ReporterWait) is { } reporterWaitProblem)
        {
            problems.Add(reporterWaitProblem);
        }

        return problems.Count > 0
            ? throw new RunConfigurationException(problems)
            : new RunSettings(LimitSizes.For(graph, options), options.GracePeriod, options.TimeProvider)
            {
                ReporterWait = options.ReporterWait,
            };
    }
}
