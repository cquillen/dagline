# 02d: Tests of the testing package and the sample; shared test support

Snapshot: a checkout of `main` (e400198). All paths relative to it.

## How I searched

- Read in full: all 7 files of `tests/Dagline.Testing.Tests/`, `samples/Dagline.Samples.Batch.Tests/BatchTasksTests.cs`, all 16 files of
  `tests/Dagline.TestSupport/`, the three test csprojs, `tests/Directory.Build.props`, `src/Dagline.Testing/PublicAPI.*.txt`,
  `docs/articles/testing-your-tasks.md`.
- Counts: `grep -c "\[Test\]"`, `grep -c "\[Arguments("` per file. Helper usage: `grep -rwo <Name>` (occurrences) and `grep -rlw` (files) per
  project (`tests/Dagline.Tests`, `tests/Dagline.Spectre.Tests`, `tests/Dagline.Testing.Tests`, `samples/Dagline.Samples.Batch.Tests`,
  `benchmarks`). Driving/recording/journal approaches: `grep -rPo` with patterns such as `ScriptedRun\.Start`, `Runner\.RunAsync`,
  `(?<!Quick)Journal\.New\(`, `new PausedBody`, `class \w+.*: IReporter`. File overlaps with `comm`.
- Read excerpts only of `tests/Dagline.Tests/{ReporterStopTests,ReporterWaitTests,RunLoopTests}.cs` (local reporters) and
  `tests/Dagline.Spectre.Tests/{DisplayRun,Screen,ScriptedConsole}.cs` (headers).

## 1. Classification of tests

Totals: Dagline.Testing.Tests 86 tests (2 of them with `[Arguments]`: 4 + 2 = 6 cases), sample 4 tests. [verified]

| File | Tests | Intent | Structure-coupled | Duplicate | No-value |
| --- | --- | --- | --- | --- | --- |
| InstantClockRunTests.cs | 5 | 5 | 0 | 0 | 0 |
| InstantClockTests.cs | 11 (6 cases in 2) | 11 | 0 | 0 | 0 |
| PackageTests.cs | 2 | 2 | 0 | 0 | 0 |
| ScriptedRunTests.cs | 20 | 19 | 0 | 1 | 0 |
| TaskHarnessTests.cs | 16 | 14 | 1 | 1 | 0 |
| TaskHarnessContinueTests.cs | 11 | 10 | 0 | 1 | 0 |
| TaskHarnessStopTests.cs | 21 | 17 | 1 | 3 | 0 |
| **Dagline.Testing.Tests** | **86** | **78** | **2** | **6** | **0** |
| BatchTasksTests.cs (sample) | 4 | 4 | 0 | 0 (deliberate overlap, see C) | 0 |

The suite is strongly intent-based: names read as behaviour, assertions are on `TaskOutcome`/`RunResult`/snapshot, nearly every test maps to a
sentence of `testing-your-tasks.md`. [verified]

### Structure-coupled [verified]
- `TaskHarnessTests.cs:189` `The_run_is_on_a_new_journal_in_a_temporary_directory_that_disposal_deletes`: finds the harness's journal by scanning
  the global temp dir for the core's journal file-name format `yyyyMMdd'T'HHmmss'Z'-*.journal` (`:244-248`), using a random far-future start
  (`:241`) to make the name unique. Couples to the core's journal naming. The `dagline-harness-` prefix and Unix mode are documented (doc line 59).
- `TaskHarnessStopTests.cs:404`: asserts `seen.GetType().IsVisible.ShouldBeFalse()` and `ShouldNotBeOfType<InstantClock>()` (`:420-421`), i.e.
  type visibility via reflection. The doc does say "The clock is not public" (line 67).
- Borderline (classified Intent): exact check counts derived from guard arithmetic, `InstantClockRunTests.cs:57` (`checks.ShouldBe(26)`),
  `TaskHarnessTests.cs:185` (`checks.ShouldBe(5)`): they pin the guard's boundary (`>` not `>=`). `InstantClockRunTests.cs:115` asserts the
  engine's message text "still running when the run stopped waiting".

### Duplicates (groups) [verified]
- A. `ScriptedRunTests.cs:88` (`An_export_that_ends_before_the_stop_lets_the_report_start`, the docs' example, doc lines 271-290) is a subset of
  `ScriptedRunTests.cs:50` (same first-ends-before-stop scenario plus a second task).
- B. `TaskHarnessTests.cs:145` (`A_clock_passed_in_is_the_one_the_body_sees`) vs `TaskHarnessStopTests.cs:425` (`A_clock_passed_in_is_used_as_is`):
  same `FakeTimeProvider` identity check, through `RunAsync` vs `RunUntilWaitingThenStopAsync`. Counted against :425.
- C. Checkpoint-across-a-stop: `TaskHarnessContinueTests.cs:430`, `TaskHarnessStopTests.cs:477` (both: stop at wait, second run sees the
  checkpoint) and the sample's `BatchTasksTests.cs:538`. Seeded re-attach: `TaskHarnessContinueTests.cs:373` vs `BatchTasksTests.cs:573`.
  Counted against StopTests:477; the sample overlap is the documented worked example and is not counted.
- D. Checkpoint before failing: `TaskHarnessContinueTests.cs:262` is subsumed by `:279` (the "a"/"aa" outcome proves the second run saw "a").
- E. Delay before the wait: `TaskHarnessStopTests.cs:26` is a subset of `:105` (same body shape; :105 adds clock and check count).
  `:140` is `:105` plus a seeded checkpoint (seeding already covered by Continue:334). Counted: :26 and :140.
- Near, not counted: `ScriptedRunTests.cs:203` (`PumpUntilAsync`, thread pool) vs `:387` (`PumpUntil`, same body) — different API members.

### No-value
None. Weakest: `TaskHarnessTests.cs:223` (`Disposing_a_harness_that_never_ran_is_harmless`, no assertion beyond not throwing). [verified]

### Other observations on these two projects
- `using Dagline.TestSupport;` in `TaskHarnessContinueTests.cs:1` and `TaskHarnessStopTests.cs:2` is unused; the project's only TestSupport use
  is one `RecordingReporter` at `InstantClockRunTests.cs:97`. [verified]
- Testing.Tests defines its own probes rather than shared ones: `Probe` (`ScriptedRunTests.cs:424`), `HeldUntilDroppedReporter`
  (`InstantClockRunTests.cs:135`), `FakeExternalSystem` (`TaskHarnessContinueTests.cs:460`), `BrokenClock` (`TaskHarnessTests.cs:250`). It
  catches bodies mid-flight with raw `TaskCompletionSource` (18 `new TaskCompletionSource`), never `PausedBody`. [verified]
- The sample repeats `Directory.CreateTempSubdirectory()` + `try/finally Delete` three times (`BatchTasksTests.cs:518, 540, 575`), as a
  consumer must (it may not reference TestSupport, and Dagline.Testing offers no temp-dir helper). [verified]
- Two fake clocks with opposite semantics for concurrent delays: `InstantClock` "With several delays in flight the time advances by each"
  (`src/Dagline.Testing/InstantClock.cs:12-13`, tested `InstantClockTests.cs:179`, expects 1+2+3 = 6 minutes), while the harness's clock moves
  "to the later of the two, not by their sum" (doc line 67). The harness's rule has no test (see last section). [verified]
- `PackageTests.cs:330` evaluates every project in `Dagline.slnx` by spawning `dotnet msbuild` per project; it is a repo-layout rule, not a
  behaviour of the package. [verified]

## 2. `tests/Dagline.TestSupport` helpers

Usage as occurrences/files. Columns: Dagline.Tests (62 files, 498 tests) | Spectre.Tests (17 files, 67 tests) | Testing.Tests | sample.
Benchmarks and the sample use none. [verified]

| Helper | What it does | Tests | Spectre | Testing | Sample |
| --- | --- | --- | --- | --- | --- |
| ConsolePresses | public face of internal `ConsoleStop.Unhooked`/`CtrlCPressed`/`SigtermReceived` | 8/1 | 0 | 0 | 0 |
| CountsByStatus (`ByStatus`) | `TaskCounts` as a dictionary of every status | 21/6 | 0 | 0 | 0 |
| DiskHeavy | `NotInParallel` key for flush-heavy tests | 1/1 | 0 | 0 | 0 |
| EventLine | an event as one short line | 12/7 | 5/2 | 0 | 0 |
| JournalCutter (+JournalCut) | every truncation of a journal, killed-process simulation | 3/2 | 0 | 0 | 0 |
| JournalEntries | journal file read back as entries in words | 18/4 | 0 | 0 | 0 |
| JournalFlushes | counts disk flushes via internal `Journal.WithWatchedFile` | 5/2 | 0 | 0 | 0 |
| JournalHeader | rewrites a journal header's description | 1/1 | 0 | 0 | 0 |
| JournalLine (internal) | the one copy of the journal line format outside the core | 0 (TestSupport only) | 0 | 0 | 0 |
| JournalWriteFailure | fails one named journal write via `Journal.WithWatchedFile` | 15/2 | 3/2 | 0 | 0 |
| PausedBody | body that runs until released (or throws) | 190/34 | 72/13 | 0 | 0 |
| PausedReporter | recording reporter held at its first event | 3/1 | 0 | 0 | 0 |
| QuickJournal | `Journal.New/Continue` with `HandedToOperatingSystem` | 15/6 | 0 | 0 | 0 |
| RecordingReporter | keeps events + snapshots; `Source`, `Ended`, `Lines` | 230/46 | 0 | 1/1 | 0 |
| StoppedBody | body that runs until its token is cancelled, then `onStop` | 24/9 | 2/1 | 0 | 0 |
| TemporaryDirectory | per-test dir under `%TEMP%/dagline-tests/<guid>`, `CopyIn` | 136/18 | 8/4 | 0 | 0 |

- Used by one project only: 9 of 16 (ConsolePresses, CountsByStatus, DiskHeavy, JournalCutter, JournalEntries, JournalFlushes, JournalHeader,
  PausedReporter, QuickJournal) — all Dagline.Tests only, against the rule "a helper that both test projects use". DiskHeavy's own doc says
  "in one test project" (`DiskHeavy.cs:4`). Shared by Tests+Spectre: 6 (EventLine, JournalWriteFailure, PausedBody, StoppedBody,
  TemporaryDirectory; RecordingReporter is Tests + 1 use in Testing.Tests, none in Spectre). [verified]
- Duplicates with `src/Dagline.Testing` [verified]: none of its public types are duplicated (the "scripted driver" AGENTS.md still lists in
  TestSupport no longer exists there; it is `ScriptedRun`). Logic duplicated with the package's internals: `QuickJournal` (`QuickJournal.cs:15,
  20`) = `TaskHarness.cs:218-219` (`Journal.New/Continue` with `HandedToOperatingSystem`); `TemporaryDirectory` ≈ `TaskHarness.cs:320`
  (`CreateTempSubdirectory("dagline-harness-")`) with different location and permissions; `RecordingReporter` ≈ the harness's private
  `WaitWatcher : IReporter` (`TaskHarness.cs:323`) only in role.
- Duplicates within TestSupport [verified]: `PausedReporter` (`PausedReporter.cs:10-47`) repeats `RecordingReporter`'s lock/events/snapshots/
  `Lines` code verbatim (`RecordingReporter.cs:9-52`) and adds a hold on the first event. `PausedBody` and `StoppedBody` share the
  `Started : Task<TaskContext>` + `Body` shape but differ in trigger (release vs token); not duplicated logic.
- Held-reporter variants outside TestSupport: 12 private `IReporter` classes in test files, 7 of them "held/stuck" variants of one idea:
  `ReporterStopTests.cs:139` and `ReporterWaitTests.cs:384` `HeldReporter(string holdsOn)` are near-identical (the latter adds `Throw`);
  `RunLoopTests.cs:459` `HeldReporter` (holds at first event, = `PausedReporter`'s behaviour); `DisplayRun.cs:173` `HeldReporter(inner,
  holdBefore)`; `DrawingFailureTests.cs:131` `StuckBefore`; `ReporterWaitTests.cs:456` `BlockingReporter`; `InstantClockRunTests.cs:135`
  `HeldUntilDroppedReporter`. Plus `PausedReporter` in TestSupport. [verified]
- Helpers a consumer would plausibly want [inferred]: `RecordingReporter`/`EventLine` (asserting a run's event sequence or a custom
  reporter), `TemporaryDirectory` (the sample hand-rolls it 3 times), `CountsByStatus`. The docs steer consumers to snapshot queries
  "without a reporter" (doc line 244), which may be why none ships.
- Internal hooks reached [verified]: `src/Dagline/Dagline.csproj:16` `InternalsVisibleTo Dagline.TestSupport` (and `:17` Dagline.Tests).
  `Journal.WithWatchedFile` (`src/Dagline/Journal.cs:136`) via JournalFlushes:27 and JournalWriteFailure:100; `ConsoleStop.Unhooked`
  (`src/Dagline/ConsoleStop.cs:125`), `CtrlCPressed`, `SigtermReceived` via ConsolePresses:19-28. `JournalLine` is a second copy of the
  journal's line format (entry kind names `taskSettled`, `checkpointSaved`...; `JournalLine.cs:14-18, 59-70`) that must track the core's.
- `Dagline.TestSupport.csproj` references `Dagline.Testing`, yet no TestSupport source uses it (grep for ScriptedRun/TaskHarness/InstantClock/
  ManualHost/`Dagline.Testing` in `tests/Dagline.TestSupport/*.cs`: 0). The reference exists to flow `Dagline.Testing` transitively:
  `Dagline.Tests.csproj` and `Dagline.Spectre.Tests.csproj` do not reference it, but 24 Dagline.Tests files and 3 Spectre files use
  `ScriptedRun` through `using Dagline.Testing;`. So the engine's own tests depend on the testing package, through a hidden transitive edge. [verified]

## 3. Test-suite architecture across all test projects

Counts: occurrences in files. [verified]

(a) Ways to drive a run — at least 7, mixed within files:

| Way | Dagline.Tests | Spectre.Tests | Testing.Tests | Sample |
| --- | --- | --- | --- | --- |
| `Runner.RunAsync` (real threads) | 330 / 50 | 8 / 5 | 4 / 1 | 0 |
| `Runner.Start` + await `Result` | 9 / 6 | 0 | 1 / 1 | 0 |
| `ScriptedRun.Start` (pumped) | 146 / 24 | 5 / 3 (+`DisplayRun.Start` 53 / 12, wraps ScriptedRun) | 12 / 1 | 0 |
| `TaskHarness.For` | 0 | 0 | 48 / 3 | 4 / 1 |
| `new FakeTimeProvider` | 94 / 20 | 5 / 3 | 3 / 2 | 0 |
| `new InstantClock` | 0 | 0 | 21 / 5 | 3 / 1 |
| `new PausedBody` / `new StoppedBody` | 184 / 34; 24 / 9 | 66 / 13; 2 / 1 | 0 | 0 |
| raw `new TaskCompletionSource` | 14 | 1 | 18 | 0 |

- In Dagline.Tests, 21 files use both `ScriptedRun` and `Runner.RunAsync/Start`; 21 use both `ScriptedRun` and `PausedBody`; 13 use
  `PausedBody` without `ScriptedRun`. `PausedBody`'s contract is written for real threads ("The task settles soon after, on another thread:
  await a signal before asserting", `PausedBody.cs:28`), while under ScriptedRun it settles on the pump. Two threading models share one helper.
- Dagline.Tests never uses `InstantClock`; Testing.Tests and the sample never use PausedBody. Each project picked its own idiom.

(b) Ways to record what happened — at least 5:
- `RecordingReporter` (`Events`, `Snapshots`, `Lines`): 223 constructions in 46 Dagline.Tests files, 1 in Testing.Tests, 0 in Spectre.
- `EventLine.Describe` strings: 12/7 Tests, 5/2 Spectre (also inside RecordingReporter/PausedReporter `Lines` and the local HeldReporters).
- Plain-text output capture with `StringWriter`: 33 in 2 Dagline.Tests files (PlainTextReporter 37/2), 7 in 2 Spectre files.
- Terminal emulation: Spectre `TestConsole` (9 / 3) read through `Screen` and `DisplayRun` (`HandledLines` reporter, `DisplayRun.cs:159`).
- `TaskOutcome` (harness) and snapshot queries on `RunResult` (all projects).
- Plus 12 ad hoc private reporters (above).

(c) Ways to set up a journal — 4:
- `Journal.None`: 255/46 Tests, 17/9 Spectre, 17/2 Testing.
- `TemporaryDirectory` + `Journal.New`/`Continue` (durable default): `new TemporaryDirectory(` 130/18 Tests, 8/4 Spectre; `Journal.New(`
  (excluding QuickJournal) 107/16 and 8/4; `Journal.Continue(` 83/15 and 3/3.
- `QuickJournal.New/Continue`: 15 in 6 files (Dagline.Tests only); raw `JournalDurability.` 10 in 2 files.
- The harness's own (internal, temp dir + `HandedToOperatingSystem`); the sample's `Directory.CreateTempSubdirectory` for its fake scheduler.
- Observation: `DiskHeavy.cs:15` says a non-durability test on a real journal "uses QuickJournal", but `Journal.New(` with default durability
  appears 107 times in 16 files vs `QuickJournal` 15 in 6 files, and `DiskHeavy.Key` is used once. I did not judge which of the 107 are about
  durability. [verified counts; compliance inferred]

One shared approach? No. There are shared building blocks (TestSupport) but no shared fixture or builder: every test builds its graph inline
with `new GraphBuilder()` and its `RunOptions` inline (no options/graph builder helper found in TestSupport); clocks, bodies and recorders are
chosen per file; Spectre has its own fixture (`DisplayRun`) layered on ScriptedRun. Test data (fixed start instants) repeats:
`new(2000, 1, 1, ...)` `_start` in 3 Testing.Tests files (`InstantClockRunTests.cs:7`, `InstantClockTests.cs:5`, `ScriptedRunTests.cs:7`),
`DisplayRun.RunStart` 2026-11-11 in Spectre. [verified for listed files; not inventoried across Dagline.Tests]

## Behaviours of Dagline.Testing not protected by an intent test

Searched Testing.Tests and the sample; ScriptedRun is also exercised by 24 Dagline.Tests files, which I did not inventory per behaviour.
[verified absent from Testing.Tests unless noted]

Harness:
- Harness's own clock: two delays in flight move it to the later, not the sum (doc 67); starts at 2000-01-01 UTC; local zone UTC; only
  forward; guard counts fake time across runs (doc 69).
- Journal handed to the OS, never flushed (doc 59); nothing touches the disk before the first run (only "body not run" is tested, :8).
- Body starts on the caller's thread under the harness's synchronization context (doc 59) — only shown for ScriptedRun via `Probe`.
- Unlimited reporter wait (doc 59, 69); unlimited grace period is tested (StopTests:444).
- `StatusText` null when cleared, line breaks kept; `WaitingText` on one line, null when the wait gave no text (doc 37, 39).
- Planted checkpoint publishes no event; a null or empty checkpoint plants none (doc 143).
- Already-cancelled token on a harness whose task already succeeded returns "the earlier success it was" (doc 173; only the Ready case, :370).
- `DisposeAsync` throwing `IOException` when the directory cannot be deleted (`TaskHarness.cs:195`); `For(null)` → `ArgumentNullException`.
- One run at a time / not thread-safe (doc 63): no test (may be untestable by design).

ScriptedRun:
- `PumpUntil`/`PumpUntilAsync` returning `false` when the limit runs out; null `condition`, negative limits, negative `Advance` →
  `ArgumentOutOfRangeException` (`ScriptedRun.cs:149, 168, 185, 307`).
- Grace period and reporter wait measured on the scripted clock (doc 304) — not in Testing.Tests; possibly covered in Dagline.Tests
  (GracePeriodTests, ReporterWaitTests use ScriptedRun) [inferred].
- `await source.CancelAsync()` in a body leaves the pump (doc 310; only `Cancel()` tested, :30).
- `Pump`/`PumpLoop`/`PumpReporters` return values (only `PumpBodies() == 1`, :259); `PumpReporters` has no test of its effect.
- `Run.Drain` through a scripted run (doc 293) — not in Testing.Tests (DrainTests in Dagline.Tests uses ScriptedRun) [inferred covered].

InstantClock / TaskOutcome:
- InstantClock thread safety (`InstantClock.cs:33`).
- `TaskOutcome` record equality / `ToString` (generated; low risk).

## Not covered
- Per-test classification of Dagline.Tests and Spectre.Tests (other parts of step 2).
- Whether each of the 107 durable `Journal.New` uses is a durability test.
- Runtime behaviour (no build or run, per brief); flakiness.
