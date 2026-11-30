namespace Dagline.Tests;

/// <summary>Small graphs that several test classes run: <c>using static Dagline.Tests.TestGraphs;</c>, then <c>Chain(prepare.Body, Succeeds)</c>.</summary>
internal static class TestGraphs
{
    private static readonly string[] _chainNames = ["prepare", "load", "publish"];

    /// <summary>A body that ends at once, so its task succeeds.</summary>
    public static Task Succeeds(TaskContext context) => Task.CompletedTask;

    /// <summary>
    /// A chain of one to three tasks, <c>prepare</c>, then <c>load</c>, then <c>publish</c>, each requiring the one before it, with the
    /// bodies given in that order: <c>Chain(Succeeds, Succeeds)</c> is prepare → load.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Fewer than one body, or more than three, is given.</exception>
    public static Graph Chain(params TaskBody[] bodies)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(bodies.Length, 1, nameof(bodies));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(bodies.Length, _chainNames.Length, nameof(bodies));

        var builder = new GraphBuilder();
        TaskNode? before = null;
        for (var i = 0; i < bodies.Length; i++)
        {
            var task = builder.Task(_chainNames[i], bodies[i]);
            if (before is not null)
            {
                task.Requires(before);
            }

            before = task;
        }

        return builder.Build();
    }
}
