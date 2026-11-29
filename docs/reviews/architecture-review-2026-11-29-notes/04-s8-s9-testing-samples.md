# 04: Module scan of S8 `src/Dagline.Testing` and S9 `samples/` + `benchmarks/`

Snapshot a checkout of `main` (e400198). Paths relative to it. Companion: `02d-tests-testing-support.md` (tests of these
slices; not repeated here except where a code observation depends on it).

## How I searched
- Read in full: all 9 `.cs` files of `src/Dagline.Testing` (+ csproj, PublicAPI files), `samples/Dagline.Samples.Basic/Program.cs`,
  `samples/Dagline.Samples.Batch/{Program,BatchTasks,Fakes}.cs` and `README.md`, `benchmarks/Dagline.Benchmarks/{Program,RunBenchmarks}.cs` + csproj.
- Followed out: `src/Dagline/{ConsoleStop,RunOutcome,RunOutcomeExtensions,TaskOutcome,CancellationSources,Runner}.cs`,
  `src/Dagline/Loop/{IRunHost,ThreadPoolHost}.cs`, `JournalFold.cs` (checkpoint lines), `NodeSnapshot.cs` (waiting members),
  `tests/Dagline.TestSupport/{QuickJournal,TemporaryDirectory}.cs`, `GLOSSARY.md`, `docs/articles/testing-your-tasks.md:67`, `docs/articles/concepts.md:79-91`.
- Greps (whole repo unless stated): `InternalsVisibleTo` in `*.cs/*.csproj/*.props`; `FakeTimeProvider|InstantClock|ScriptedRun|TaskHarness` in
  tests/samples/benchmarks (file and occurrence counts); `ProjectReference` in all test/sample/benchmark csprojs; usages of each internal member of
  the slice (`WhenThereIsSomethingToDoAsync|ThrowIfPastGuard|ThrowIfPast|IsPeriodic|ThrowIfOutOfRange|InstantClock.Start|DefaultGuard|HasTimers|HasWork|MoveTo|FireNext`)
  across src/tests/samples; history words (`now|instead of|used to|old engine|no longer|was|anymore|previously|legacy`) in comments of both slices;
  `TimeProvider.System`, `GetAwaiter().GetResult()|.Wait()|.Result` in Dagline.Testing; `git log`/`git blame` on the sample files.

## S8 `src/Dagline.Testing`

### A. Structure
| Type | Lines | Vis. | Does | Uses | Used by |
| --- | --- | --- | --- | --- | --- |
| ClockGuardException | 18 | public | thrown when fake time passes a guard | - | InstantClock, ScriptedClock, TaskHarness |
| Doorbell | 78 | internal | ring counter + Monitor/TCS wait, wakes a pump waiting in real time | RealTimeLimit | ManualHost, ScriptedClock (owns one), ScriptedRun |
| InstantClock | 215 | public | TimeProvider whose timers fire at once on the thread pool | ClockGuardException | ScriptedClock (5 static helpers), TaskHarness (type test), 7 test/sample files |
| ManualHost | 130 | internal | `IRunHost` with 3 queues pumped on caller's thread, `QueueContext` sync context | Doorbell, core `IRunHost` | ScriptedRun only |
| RealTimeLimit | 62 | internal struct | the one reader of the real clock | `TimeProvider.System` | Doorbell, ScriptedRun |
| ScriptedClock | 200 | internal | TimeProvider whose timers fire only when told, in due order | InstantClock statics, Doorbell | ScriptedRun, TaskHarness |
| ScriptedRun | 310 | public | starts `Run.Start(graph, options, host, ct)` on a ManualHost, pump/advance/finish API | ManualHost, ScriptedClock, Doorbell, RealTimeLimit, core Run | TaskHarness, 28 test files (174 refs) |
| TaskHarness | 340 | public | one-task run over a temp journal, returns TaskOutcome | ScriptedRun, ScriptedClock, InstantClock, GraphBuilder, Journal, IReporter | 4 files (Testing.Tests + sample tests) |
| TaskOutcome | 84 | public record | harness result: 6 fields copied from NodeSnapshot + Waited, WaitingText, Checkpoint | NodeSnapshot | TaskHarness |

- **Public-API-only rule holds** [verified]: `src/Dagline/Dagline.csproj:16-17` grants `InternalsVisibleTo` only to `Dagline.TestSupport` and
  `Dagline.Tests`; Dagline.Testing.csproj references only `Dagline`. The seam used is public `IRunHost` (`src/Dagline/Loop/IRunHost.cs:22`) and
  `Run.Start(graph, options, host, ct)` (`src/Dagline/Run.cs:113`), as ADR 0015 names. No test framework/assertion/Spectre/FakeTimeProvider reference.
- **Real clock** [verified]: `TimeProvider.System` read only in `RealTimeLimit.cs:15,32,54`; `ScriptedRun.cs:98` only compares against it. The
  single `GetAwaiter().GetResult()` is `ScriptedRun.cs:231`, after `PumpUntilTrue` proves completion, matching CODING_STANDARDS.
- **Direction** [verified]: policy-free package; every type is detail (clocks, threads, sync contexts). `ScriptedClock` reaches into `InstantClock`
  for shared statics (`ScriptedClock.cs:68,75,136,157,161` -> `InstantClock.Start/ThrowIfOutOfRange/ThrowIfPast/IsPeriodic`, `TaskHarness.cs:85`
  -> `DefaultGuard`): the public InstantClock is the de facto "fake-clock rules" home for an internal sibling. No cycles (ScriptedClock -> InstantClock one-way).
- **Ownership oddity** [verified]: the Doorbell is created by and exposed from `ScriptedClock.Doorbell` (`ScriptedClock.cs:38`); `ScriptedRun.Start`
  takes `clock?.Doorbell ?? new Doorbell()` (`ScriptedRun.cs:109`) and hands it to the ManualHost. So the clock owns the host's wake-up signal; one
  harness shares one clock, hence one doorbell, across all its runs.
- **Internal members with one caller, for the harness alone** [verified]: `ScriptedRun.Start(graph, options, ScriptedClock?, ct)` (`ScriptedRun.cs:106`,
  1 caller `TaskHarness.cs:229`) and `ScriptedRun.WhenThereIsSomethingToDoAsync` (`:238`, 1 caller `TaskHarness.cs:281`).
- **Pump loops: 4 implementations** [verified]: `ScriptedRun.PumpUntilTrue` (`:244`), `PumpUntilTrueAsync` (`:258`), `Advance`'s fire-and-pump loop
  (`:192`), and `TaskHarness.PumpToTheEndAsync` (`TaskHarness.cs:258-283`), which adds stop-at-wait and auto-fire and waits with no real-time limit
  (Finish has one). The sync/async pair duplicate structure, differing only in the wait.
- **Shallow pass-throughs** [verified]: `ScriptedRun.Pump/PumpLoop/PumpBodies/PumpReporters` (4) forward to ManualHost; `RunAsync`/`RunUntilWaitingThenStopAsync`
  forward to `RunWithAsync(bool)`. ManualHost itself is not shallow.
- **Size/shape** [verified]: types over ~200 lines: TaskHarness 340, ScriptedRun 310, InstantClock 215, ScriptedClock 200 (mostly XML docs).
  Method over 40 lines: `TaskHarness.RunWithAsync` 207-251 (45). Bool selecting behaviour: `RunWithAsync(bool stopAtWait)` and
  `PumpToTheEndAsync(..., bool stopAtWait)`. No dumping grounds.
- **Type leakage**: none public; `TaskOutcome` (public) wraps `NodeSnapshot` data. `ClockGuardException` is deliberately not a `DaglineException` (`:9`).

### B. Accretion residue
- **Two fake-clock implementations with opposite rules** [verified]. InstantClock moves time by each timer's own delay on firing
  (`InstantClock.cs:205` `clock.MoveForward(delay)`, documented "advances by each of them", `:12-13`): two concurrent 1 h and 2 h delays -> +3 h.
  ScriptedClock moves to the due time (`ScriptedClock.cs:104-106`, `_elapsed = next.Due`): -> +2 h, documented for the harness as "the later of the two,
  not by their sum" (`docs/articles/testing-your-tasks.md:67`). Shared: start instant, UTC zone, ticks frequency, range checks, periodic rule, guard
  arithmetic (both reuse InstantClock statics). Guard differs: InstantClock always has one (default 7 days), ScriptedClock optional
  (none in `ScriptedRun.Start`, 7 days in the harness). Third clock in the repo: Microsoft `FakeTimeProvider`, 107 refs in 25 test files (Dagline.Tests,
  Spectre.Tests, Testing.Tests) — barred from Dagline.Testing but the engine's own tests' main fake clock. So "how many clocks": 2 in the package
  (the "harness's own clock" is a `ScriptedClock` with a guard, `TaskHarness.cs:85`, not a third type) + FakeTimeProvider in tests.
- **Core rule restated** [verified]: `TaskHarness.cs:244-248` clears `_checkpoint` on success "(ADR 0006)... the rule is restated here"; the core's
  rule lives in `JournalFold.cs:13,131` (settle-success removes the checkpoint). Same decision in two places.
- **Outcome assembly** [verified]: `TaskOutcome` ctor (`TaskOutcome.cs:15-26`) copies Status, Failure, Message, Detail, Warnings, StatusText from
  `NodeSnapshot`; Waited/WaitingText come from a private reporter `WaitWatcher` (`TaskHarness.cs:323-339`) because a settled snapshot is never waiting;
  Checkpoint from `context.Checkpoint` captured in a `finally` (`:316`). It is a projection of NodeSnapshot plus three extras, not a copy of the
  core's outcome model.
- **Name collision** [verified]: `Dagline.TaskOutcome` (internal, `src/Dagline/TaskOutcome.cs:7`, "how a task settled": status + failure kind +
  replacing message/added detail/blocked-by) and `Dagline.Testing.TaskOutcome` (public, "what a task left behind"). GLOSSARY "Outcome" (`GLOSSARY.md:113-115`)
  = "What a settled task leaves behind: its status, a message, detail lines and warnings" — matches the Testing type; the core's internal type is a
  settle instruction under the same name.
- **Journal/temp-dir handling vs TestSupport** [verified]: `TaskHarness.cs:218-219` = `QuickJournal.New/Continue` (`QuickJournal.cs:15,20`), one line
  each; `TaskHarness.cs:320` `Directory.CreateTempSubdirectory("dagline-harness-")` vs `TemporaryDirectory` (`%TEMP%/dagline-tests/<guid>`, swallows
  IO errors on delete; the harness's `DisposeAsync` lets `IOException` out, `:195-205`). Similar, not shared (Testing may not depend on TestSupport;
  the reverse edge exists, see 02d). The sample hand-rolls temp dirs 3 times (02d).
- **Mode flag via nullable field** [verified]: `_passedClock is null` decides behaviour at 4 sites (`TaskHarness.cs:220, 229, 276, 288`) plus a type
  switch `_passedClock is InstantClock` (`:292`). `_defaultClock` is constructed even when a clock is passed (`:85`) and then unused.
- **Signal fault handling, two policies** [verified]: `ManualHost.Signal` calls `Cancel()` inline and swallows `AggregateException` (`ManualHost.cs:53-63`, catch at :59);
  `ThreadPoolHost.Signal` uses `CancelLettingCallbackFaultsGo` (`CancellationSources.cs:9-14`). Different by design (inline vs pool), both per IRunHost's contract.
- **Docs coupled to core behaviour** [verified]: InstantClock remarks (`InstantClock.cs:24-31`, reporter wait and grace period) and ClockGuardException (`:4-6`) describe the run's
  reporter wait, grace period and the harness — a change to those core rules needs edits here too.
- History-narrating comments: 0 in S8 (all hits of the grep were "was made"/"instead of spinning" in present-tense descriptions) [verified].
- No dead members: every internal member listed above has >=1 caller in src [verified].

### C. State and side effects
- Logic runs without file system except TaskHarness (temp dir + journal file, by design); no network. Real clock only in RealTimeLimit.
- Shared mutable state [verified]: Doorbell `_rings/_nextRing` under `lock(object)` + Monitor; ManualHost 3 `ConcurrentQueue`s; ScriptedClock `_timers/_elapsed/_sequence`
  under `Lock`, timer `Due/Sequence/Period` mutated under the clock's lock; InstantClock `_elapsedTicks` Interlocked, each timer `_schedule/_disposed` under its `Lock`.
  Ambient: `SynchronizationContext.SetSynchronizationContext` per pump (`ManualHost.cs:103-115`). Statics: readonly only (`InstantClock.Start/DefaultGuard/_maxTime`,
  `TaskHarness._taskPath`).
- TaskHarness fields `_checkpoint` (written in body's `finally`, possibly off the pump if the body left it), `WaitWatcher.Waited/WaitingText` (written in
  deliveries), read after `await Run.Result` — no explicit sync; relies on the result's completion ordering [inferred].
- Temporal coupling [verified lines; consequence inferred]: the seed checkpoint is planted only while `_journalId is null` (`TaskHarness.cs:307`), and
  `_journalId` is set in the `finally` after the first run (`:239`). A first run whose token is already cancelled creates the journal without running the
  body, so the seed is never planted in any later run [inferred]. ScriptedRun: `Advance/FireNextTimer` throw unless the run owns its clock (`:300`);
  `Finish` fires no timer, so callers must Advance first (documented).
- Cancellation/limits handled structurally via RealTimeLimit; argument validation copied per public method (`ThrowIfNegative` 3 sites, one helper).

## S9 `samples/` and `benchmarks/`

### Samples: stale text vs behaviour [verified]
1. `samples/Dagline.Samples.Batch/README.md:69` (blame f674a8c, 2026-11-12, before drain split 5fd6478 on 11-27): "press Ctrl+C once. The display shows
   the stop, the waiting job tasks are cancelled, and the run exits with 2 ... the cancelled job tasks wait on the same job ids". The hook now drains on
   the first press (`ConsoleStop.cs:16-17,138-140`); a drain does not tell running tasks (`docs/articles/concepts.md:87`), so the waiting job tasks keep
   waiting and finish; no task is cancelled by one press. The walk-through's re-attach demo needs two presses.
2. `README.md:36` exit-code table: "2 | The run was stopped." — omits drained (`RunOutcome.cs:14`, concepts.md:79). Line 37 (code 3) was added in e400198
   but line 36 was not touched.
3. `samples/Dagline.Samples.Basic/Program.cs:52`: "0 ... 1 ... and 2 when the run was drained or stopped" — omits 3/unrecorded (`RunOutcomeExtensions.cs:22`).
   The Batch sample's equivalent comment (`Program.cs:226-227`) lists 3.
4. Checked and current: Batch `Program.cs:220-221` (first Ctrl+C drains, second or SIGTERM stops, one more kills — matches `ConsoleStop.cs:22-24`);
   Basic `:46-47`; README "at most four per shard", "three at a time", "About 30 tenants warn" (750/25) match `Program.cs:163-164`, `Fakes.cs:49`.
5. Divergent policies between the two samples: Basic skips in-use journals when choosing one to continue (`Basic/Program.cs:33`
   `j.Ending is not JournalEnding.InUse`); Batch deliberately does not and lets the run refuse (`Batch/Program.cs:166-167`).
6. Batch `Program.cs:215` catches exactly the 5 exceptions `Runner.Start` documents (`Runner.cs:125-139`): a new start exception means a sample edit.
- Newcomer standard: Basic 53 lines, inline. Batch 201 (top-level script with hand-parsed options), BatchTasks 91, Fakes 197 (two fakes + seeding);
  `FakeScheduler` uses JSON files and `TimeProvider.System` (`Program.cs:117`) by design (jobs outlive the process). Language: shards/tenants/entities/jobs
  only; generic. No history-narrating comments.

### Benchmarks [verified]
- 9 `[Benchmark]` scenarios in `RunBenchmarks.cs:96-136`: HeldByLimits (1,500 tasks, 10 shards, limit 2), HeldByOneSmallLimit (10,000, one limit of 4),
  ManyReadyAtOnce (20,000 no deps), ProgressDuringABurst (3 spinning reporters + hub releasing 20,000), OnAJournalFile (160 tasks, durable journal),
  LargeGraph (2,048 chained, 4-deep groups), FrequentProgress (200,000 status/count reports), WarningsBeyondKept (256 x 250 warnings),
  BeginAndEndWaiting (1,024 x 4 waiting scopes). Each checked once in `[GlobalSetup]` (`:80-89`).
- Public API only: references `Dagline` alone, no IVT grant to Benchmarks; all via `Runner.RunAsync`, `GraphBuilder`, `PlainTextReporter(TextWriter.Null)`,
  `Journal.None/New`. Real threads (no ScriptedRun/host), `Task.Factory.StartNew(LongRunning)` for the burst (`:360-364`).
- Residue: `Options()` (`:145-150`) sizes `shard-1..10` limits for every scenario using it, including LargeGraph/FrequentProgress/Warnings/Waiting and
  the unlimited `_onAJournal` (`Sharded(..., limited:false)`, `:70,174`) that name none — relies on unknown limit names being ignored. Class comment says
  "nothing reads the counts on a snapshot" (`:16`), while `Check` reads `result.Snapshot.WarningCount` (`:186`) — setup only, not measured.
  Bool params selecting behaviour: `Sharded(..., bool limited)`, `Nested/AddLevels/AddTasks(..., bool chained, ...)`; `AddLevels` has 5 params. 384 lines.
  OnAJournalFile makes a new journal per invocation in one directory, deleted only at GlobalCleanup.

## Not covered
- Did not run anything; behaviour claims rest on reading. Did not verify README timing claims ("two and a half minutes") or scenario 4.
- Did not inventory which Dagline.Tests use FakeTimeProvider vs ScriptedRun's clock per behaviour (see 02d §3).
- Did not read `docs/articles/testing-your-tasks.md` beyond line 67 and the grep hits, nor the package README.
