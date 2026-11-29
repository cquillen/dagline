using Dagline;
using Dagline.Spectre;

// The graph: one group that holds two tasks. The second requires the first, so it runs only once the first has succeeded.
var builder = new GraphBuilder();
var shard = builder.Group("shard-1");

var load = shard.Task("load", async context =>
{
    context.SetStatusText("loading entities");
    await Task.Delay(TimeSpan.FromSeconds(3), context.TimeProvider, context.CancellationToken);
    context.SetMessage("loaded 40 entities");
});

shard.Task("store", async context =>
{
    context.SetStatusText("storing entities");
    for (var stored = 10; stored <= 40; stored += 10)
    {
        await Task.Delay(TimeSpan.FromSeconds(1), context.TimeProvider, context.CancellationToken);
        context.SetCount(stored, total: 40);
    }

    context.SetMessage("stored 40 entities");
}).Requires(load);

var graph = builder.Build();

// The journal: continue the newest one that is not finished, so that a run you stopped carries on where it left off.
// When there is none, start a new one. The journals are kept beside the program.
var directory = Path.Combine(AppContext.BaseDirectory, "journals");
var listing = await Journals.ListAsync(directory);
var open = listing.Journals.LastOrDefault(j => !j.IsFinished && j.Ending is not JournalEnding.InUse);

var journal = open is null
    ? Journal.New(directory, "basic sample")
    : Journal.Continue(directory, open.Id);

// The run: the display on a terminal, or plain text when output is redirected.
var run = Runner.Start(graph, new RunOptions
{
    Journal = journal,
    Reporters = [SpectreReporter.Create()],
});

// A Ctrl+C drains the run: nothing new starts and the running tasks finish. A Ctrl+C once it is draining, whoever asked for the
// drain, or a SIGTERM, stops it: the running tasks are told to end, and the run waits for them for its grace period.
using var console = ConsoleStop.Hook(run);

var result = await run.Result;

// The process exits with 0 when every task succeeded, 1 when one did not, 2 when the run was drained or stopped, and 3 when a
// journal write failed, so the journal is missing some of the run.
return result.Outcome.ToExitCode();
