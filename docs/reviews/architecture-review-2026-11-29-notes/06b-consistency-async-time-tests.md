# 06b: consistency of async/concurrency, time access, and test structure

Snapshot e400198, read-only. All counts by grep over `*.cs` excluding `obj/` and `bin/`; lines starting `///` excluded where noted.
Shell function used throughout: `grep -rnE --include='*.cs' --exclude-dir=obj --exclude-dir=bin <pattern> <scope>`.
Single-line greps: a call split across lines (e.g. a `durability:` argument on the next line) is under-counted where noted.

---

## 1. Async, cancellation and concurrency (scope `src/`, 3 packages)

### 1.1 `await` sites and `ConfigureAwait`

Patterns: `\bawait\b` (minus `///`), then split by `ConfigureAwait(false)` / `ConfigureAwait(true)` / neither.

| Approach | Count | Sites |
|---|---|---|
| `ConfigureAwait(false)` | 8 | JournalFile.cs:122, Journals.cs:61, RealTimeLimit.cs:43, :54, ScriptedRun.cs:263, TaskHarness.cs:233, :234, :281 |
| `ConfigureAwait(true)` | 6 | see below |
| neither | 1 | Loop/RunLoop.cs:130 |
| **total** | **15** | `Dagline.Spectre` has **0** awaits [verified] |

Dominant: `false` (8 of 15), but `true` is close behind (6 of 15): the core package itself has only 2 `false` awaits against 4 `true` and 1 bare. [verified]

Every `ConfigureAwait(true)`, judged against _Async and failure_ ("exceptions, each so that a continuation resumes on the host that started the work (ADR 0015): the await of a task body and of a reporter's call in the run's loop; the awaits inside `TaskContext.WaitUntilAsync` ...; and, in `Dagline.Testing`, the harness's await of the body it wraps and of the checkpoint it saves before that body runs"):

| Site | What | Sanctioned? |
|---|---|---|
| src/Dagline/Loop/HostedDelivery.cs:170 | `reporter.OnEventAsync(...)` | yes: "a reporter's call in the run's loop" (it is in `HostedDelivery`, not `RunLoop`, but it is the loop's reporter delivery) [verified] |
| src/Dagline/Loop/RunLoop.cs:319 | `task.Body(context)` | yes: "the await of a task body" [verified] |
| src/Dagline/TaskContext.cs:486 | `check(cancellationToken)` in `CheckUntilDone` | yes: "awaits inside `TaskContext.WaitUntilAsync`" (the helper's private body) [verified] |
| src/Dagline/TaskContext.cs:488 | `Task.Delay(interval, TimeProvider, ct)` | yes, same [verified] |
| src/Dagline.Testing/TaskHarness.cs:309 | `context.SaveCheckpointAsync(_seed, CancellationToken.None)` | yes: "the checkpoint it saves before that body runs" [verified] |
| src/Dagline.Testing/TaskHarness.cs:312 | `_body(context)` | yes: "the harness's await of the body it wraps" [verified] |

All 6 are sanctioned. Each carries a `//` comment giving the reason (HostedDelivery.cs:169, TaskContext.cs:481-483, TaskHarness.cs:298-300). RunLoop.cs:319: no comment checked. [verified for the three cited]

Missing `ConfigureAwait`: 1 site, src/Dagline/Loop/RunLoop.cs:130 `await Inbox.WaitAsync();`. `Inbox.WaitAsync` returns `InputPosted`, a custom `ICriticalNotifyCompletion` awaiter (Loop/Inbox.cs:66, :105-128) that hands the continuation to the host and has no `ConfigureAwait`. CA2007 does not apply to a custom awaitable, so the build passes; the standard's text "every `await` ends in `ConfigureAwait(false)`" does not name this exception. Its behaviour (no context flows; the host runs the turn) is stated in Inbox.cs:118 comment. [verified] Not listed among the standard's exceptions: a gap in the standard's wording rather than a breach in behaviour [inferred].

### 1.2 Blocking and thread-start primitives (`src/`)

| Pattern | Count | Sites | Judgement |
|---|---|---|---|
| `.Result` (blocking) | 1 | src/Dagline.Testing/ScriptedRun.cs:231 `Run.Result.GetAwaiter().GetResult()` | sanctioned: "`ScriptedRun.Finish` reads its result with `GetAwaiter().GetResult()` only once it has pumped the result to completion" [verified] |
| `.Result` (property, non-blocking) | 5 | Run.cs:31, Runner.cs:173 (`Start(...).Result` is the `Run.Result` Task, not a blocking read), ScriptedRun.cs:224, TaskHarness.cs:234, :264 | not blocking [verified] |
| `.Wait(` | 1 | src/Dagline.Testing/Doorbell.cs:57 `Monitor.Wait(_gate, left)` | sanctioned: under `ScriptedRun.PumpUntil`, which "blocks the test's thread by design, waiting in real time with a limit" [verified] |
| `async void` | 0 | | |
| `Task.Run` | 2 | src/Dagline/Loop/ThreadPoolHost.cs:19, :21 (body start, reporter delivery) | the production host; the one place work is put on the pool [verified] |
| `ThreadPool.` | 2 | src/Dagline/OnThePool.cs:9 `UnsafeQueueUserWorkItem`; src/Dagline.Testing/InstantClock.cs:194 `QueueUserWorkItem` | [verified] |
| `ContinueWith` | 1 | src/Dagline/CancellationSources.cs:10 (observes a callback fault of `CancelAsync`, `TaskScheduler.Default`) | [verified] |
| `new Thread`, `Task.Factory` | 0 | | |
| `SynchronizationContext` | 1 file | src/Dagline.Testing/ManualHost.cs:99-128 (`QueueContext`) | the scripted host [verified] |

Observation: three different ways of putting work on the pool coexist in `src/Dagline` (`Task.Run` in ThreadPoolHost, `ThreadPool.UnsafeQueueUserWorkItem` in OnThePool, `CancelAsync().ContinueWith(..., TaskScheduler.Default)` in CancellationSources), each for a different reason (task vs fire-and-forget action without execution context vs cancel without running callbacks inline). [verified sites; reasons inferred from their doc comments]

### 1.3 Methods that await but take no `CancellationToken`

Pattern: `\basync\b` in `src/` (11 async methods), each read.

| Method | Token? | Status |
|---|---|---|
| Dagline/JournalFile.cs:108 `ReadAsync(location, ct)` | yes, passed to `CopyToAsync` | ok |
| Dagline/Journals.cs:49 `ListAsync(directory, ct = default)` | yes, passed | ok |
| Dagline/Loop/HostedDelivery.cs:163 `DeliverAsync()` | **no**; uses field `_dropped.Token` for the reporter | not named by any exemption [verified]; the token is the delivery's own drop source, not a caller's [inferred] |
| Dagline/Loop/RunLoop.cs:120 `RunAsync()` | **no** | not named by any exemption [verified]; the caller's token is registered as a stop input (RunLoop.cs:108) rather than passed [verified] |
| Dagline/Loop/RunLoop.cs:312 `RunBodyAsync(task, context)` | no | sanctioned by _A task body's token rides in its context_ ("a private method that is handed a task body and its context and invokes the one with the other") [verified] |
| Dagline/TaskContext.cs:473 `CheckUntilDone(interval, check, text, ct)` | yes, passed to both awaits | ok |
| Dagline.Testing/RealTimeLimit.cs:38 `CompletesInTimeAsync(task)` | no | sanctioned by name in _Cancellation flows through_ [verified] |
| Dagline.Testing/ScriptedRun.cs:258 `PumpUntilTrueAsync(condition, limit)` | no | the private body of `PumpUntilAsync`, which is exempt by name; the private method itself is not named [verified] |
| Dagline.Testing/TaskHarness.cs:207 `RunWithAsync(stopAtWait, ct)` | yes, but **not passed** to `PumpToTheEndAsync` (:233) | the token goes to `ScriptedRun.Start` (:230) only [verified] |
| Dagline.Testing/TaskHarness.cs:258 `PumpToTheEndAsync(scripted, stopAtWait)` | **no**; awaits `WhenThereIsSomethingToDoAsync()` (no token either) | not named by any exemption [verified] |
| Dagline.Testing/TaskHarness.cs:301 `RunBodyAsync(context)` | no | sanctioned (task-body pattern; the `CancellationToken.None` at :309 has its `//` reason at :306-307) [verified] |

Non-exempt by the standard's wording: 3 (HostedDelivery.DeliverAsync, RunLoop.RunAsync, TaskHarness.PumpToTheEndAsync), plus 1 private helper under an exempt public (ScriptedRun.PumpUntilTrueAsync). [verified]

### 1.4 Synchronisation primitives per file (`src/`, `///` excluded)

Pattern: `\block \(|Monitor\.|Interlocked\.|Volatile\.|\bvolatile\b|SemaphoreSlim|ManualResetEvent|Channel|Concurrent(Queue|Dictionary|Bag)|TaskCompletionSource|new Lock|SpinWait|ReaderWriterLock`.

| File | lock (`Lock` type) | Monitor | Interlocked | Volatile./volatile | Concurrent* | TCS | Mechanisms |
|---|---|---|---|---|---|---|---|
| Dagline/ConsoleStop.cs | 3 | | | | | | 1 |
| Dagline/PlainTextReporter.cs | 2 | | | | | | 1 |
| Dagline/WaitingScope.cs | | | 1 (Exchange) | | | | 1 |
| Dagline/Loop/CheckpointSave.cs | | | | | | 1 | 1 |
| Dagline/Loop/CurrentSnapshot.cs | | | | 2 `volatile` fields | | | 1 |
| Dagline/Loop/TaskCheckpoints.cs | | | | 2 `Volatile.` | | | 1 |
| Dagline/Loop/RunLoop.cs | | | | | | 1 (+ CTS) | 1 |
| **Dagline/Loop/HostedDelivery.cs** | 5 | | 1 (Decrement) | | | | **2** |
| **Dagline/Loop/TaskSample.cs** | 7 | | | 5 `Volatile.` | | | **2** (double-checked `_countsUntaken`, :139-141) |
| **Dagline/Loop/Inbox.cs** | | | 4 (2 MemoryBarrier, 2 Exchange) | 1 `volatile bool` | 1 ConcurrentQueue | | **3** |
| Dagline.Spectre/Display.cs | 3 | | | | | | 1 |
| Dagline.Testing/ScriptedClock.cs | 6 | | | | | | 1 |
| **Dagline.Testing/InstantClock.cs** | 3 | | 3 (Read/Add) | | | | **2** |
| **Dagline.Testing/Doorbell.cs** | 4 (on `object`, not `Lock`) | 2 (Wait, PulseAll) | | | | 2 | **3** |
| Dagline.Testing/ManualHost.cs | | | | | 3 ConcurrentQueue fields | | 1 |

Totals: `lock` 33 statements in 9 files; `Interlocked` 10 in 4 files; `Volatile`/`volatile` 10 in 4 files; `ConcurrentQueue` 2 files; `TaskCompletionSource` 3 files; `SemaphoreSlim`, `ManualResetEvent*`, `Channel`, `ConcurrentDictionary`, `SpinWait`, `ReaderWriterLock`: 0. [verified]
Dominant: `lock` on a `System.Threading.Lock` field named `_gate` (8 of 9 lock files; the 9th, Doorbell.cs:13, uses `object` with a `//` reason: `Monitor.Wait` needs it). [verified]
Files with 2+ mechanisms: Inbox.cs (3), Doorbell.cs (3), HostedDelivery.cs, TaskSample.cs, InstantClock.cs. Inbox.cs carries `//` reasons for its fences (:120-121). [verified]

### 1.5 `CancellationTokenSource` creation and disposal; `Register`

| Site | What | Disposed? |
|---|---|---|
| src/Dagline/Loop/HostedDelivery.cs:110 `_dropped = new()` | per-reporter drop source | **never disposed** (no `Dispose` of `_dropped` in file); cancelled via `host.Signal(_dropped)` :256 [verified] |
| src/Dagline/Loop/RunLoop.cs:40 `_tasksTokenSource = new()` | tasks' token | **never disposed**; cancelled via `_host.Signal(...)` :206 [verified] |

Cancelling goes through `IRunHost.Signal(CancellationTokenSource)` (IRunHost.cs:49): `ThreadPoolHost.cs:23` → `CancelLettingCallbackFaultsGo` (CancelAsync + ContinueWith); `ManualHost.cs:53-57` → `source.Cancel()` catching `AggregateException`. Two cancel styles, one per host, by design of the seam. [verified] No `CreateLinkedTokenSource`, no `CancelAfter`. [verified]

Registrations: 2 sites, both unregistered with `Unregister()` (not `Dispose()`):
- src/Dagline/Loop/RunLoop.cs:108 `cancellationToken.UnsafeRegister(... Stop(StopRequester.App) ...)`, unregistered :367.
- src/Dagline.Spectre/Display.cs:70 `cancellationToken.Register(... Abandon() ...)`, unregistered :80 and :126.
One uses `UnsafeRegister` (no execution-context flow), the other `Register`. [verified]

---

## 2. Time and clock access (scope `src/`)

Pattern: `GetUtcNow|GetTimestamp|GetElapsedTime|CreateTimer|Task\.Delay|DateTime(Offset)?\.(Now|UtcNow|Today)|Stopwatch|TickCount|TimeProvider\.System|GetLocalNow|WaitAsync\(`.

| Kind | Sites |
|---|---|
| `GetUtcNow` (reads) | Dagline/RunLoop.cs:139 (the loop, once per timed input); Dagline/JournalFile.cs:71 (journal creation, called from `Run.Start` → `options.Journal.Open(settings.TimeProvider)`, Run.cs:123, on the caller's thread before the loop starts); Dagline/PlainTextReporter.cs:264; Dagline.Spectre/Display.cs:117 |
| `GetTimestamp`/`GetElapsedTime` | Dagline/PlainTextReporter.cs:231, :252; Dagline.Testing/RealTimeLimit.cs:15, :32 (`TimeProvider.System`, by design: real-time limit) |
| `CreateTimer` | Dagline/RunLoop.cs:350 (reporter wait / grace period); Dagline/PlainTextReporter.cs:205 (idle line); Dagline.Spectre/Display.cs:74 (redraw) |
| `Task.Delay` with provider | Dagline/TaskContext.cs:488 |
| `Task.Delay` without provider | 0 |
| `WaitAsync(TimeSpan, TimeProvider.System)` | Dagline.Testing/RealTimeLimit.cs:54 |
| `TimeProvider.System` defaults | Dagline/RunOptions.cs:72; Dagline/PlainTextReporter.cs:130; Dagline.Spectre/AutoReporter.cs:12; Dagline.Testing/ScriptedRun.cs:98 (detects the default to swap in `ScriptedClock`) |
| `DateTime*.Now/UtcNow`, `Stopwatch`, `Environment.TickCount`, `new Timer`, `PeriodicTimer` | 0 |
| Clock implementations | Dagline.Testing/InstantClock.cs, ScriptedClock.cs (overrides) |

All reads go through an injected `TimeProvider`. [verified]

The loop's clock: inside `src/Dagline/Loop/` the run's clock is read at exactly one site, RunLoop.cs:139 (`input.IsTimed ? _clock.GetUtcNow() : default`), and the value is passed to `_core.Apply(input, now)` (:153), matching the ADR 0015 amendment ("the loop read the run's clock once for each input it takes ... for every input but the message, detail lines and a reported failure"). [verified] One other read of the run's clock is outside the loop: JournalFile.cs:71, the new journal's creation time, read in `Run.Start` before the loop exists. [verified] Whether that time is the same as the run-start event's time was not checked [not covered]. Reporters (PlainTextReporter, Display) read their own clock, which may be a different `TimeProvider` from the run's. [verified that each takes its own provider]

`src/BannedSymbols.txt` (applied to all `src/` projects via src/Directory.Build.props:19-22) bans: `DateTime.Now`, `DateTime.UtcNow`, `DateTimeOffset.Now`, `DateTimeOffset.UtcNow`, 4 `Task.Delay` overloads without a provider, 2 `Thread.Sleep` overloads, type `Stopwatch`. [verified]
Not banned (none used today): `DateTime.Today`, `Environment.TickCount`/`TickCount64`, `System.Threading.Timer` / `System.Timers.Timer` / `PeriodicTimer`, `Task.WaitAsync(TimeSpan)` without provider, `CancellationTokenSource(TimeSpan)` / `CancelAfter`, `Monitor.Wait(timeout)`, `SpinWait`. [verified absent from the file]
`src/Dagline/Dagline.csproj:10` adds a second list, `BannedSymbols.Console.txt`, for the core only (not read here).

---

## 3. Test structure and test data setup

Scope: `tests/Dagline.Tests` (62 files, 498 `[Test]`, 93 `[Arguments(`), `tests/Dagline.Spectre.Tests` (17, 67, 14), `tests/Dagline.Testing.Tests` (7, 86, 6), `samples/Dagline.Samples.Batch.Tests` (1, 4, 0), `tests/Dagline.TestSupport` (16 files, 0 tests).
Counts are "occurrences/files". Columns: Core = Dagline.Tests, Spec = Spectre.Tests, Tst = Testing.Tests, Batch = Samples.Batch.Tests, Sup = TestSupport.

### (a) Driving a run

| Approach | Core | Spec | Tst | Batch | Note |
|---|---|---|---|---|---|
| `Runner.RunAsync` | 330/50 | 8/5 | 4/1 | 0 | dominant in Core by occurrence |
| `ScriptedRun.Start` | 146/24 | 5/3 | 12/1 | 0 | |
| `Runner.Start` | 9/6 | 0 | 1/1 | 0 | minority |
| `TaskHarness.For` | 0 | 0 | 51/3 | 4/1 | |
| `DisplayRun.StartAsync` (Spectre helper over ScriptedRun) | 0 | 71/14 | 0 | 0 | dominant in Spectre |
| direct `StepCore` | 15/2 | 0 | 0 | 0 | SlotTryTests.cs, StepCoreEffectTests.cs: both sanctioned exceptions in CODING_STANDARDS _Tests_ [verified] |

`Runner.Start` sites (all): Dagline.Testing.Tests/InstantClockRunTests.cs:98; Dagline.Tests/ConsoleStopTests.cs:134, DrainTests.cs:192, EndingEarlyTests.cs:311, JournalListingTests.cs:378, ReporterWaitTests.cs:317, :339, RunTests.cs:157, :177, :196. Five of the ten are `Should.Throw` checks of argument/config errors. [verified]
Mixed files: 19 Core files use both `Runner.RunAsync` and `ScriptedRun.Start` (CheckpointTests, EndingEarlyTests, FailedJournalWriteTests, GracePeriodTests, JournalListingTests, LimitTests, MaxRunningTasksTests, MessageAndDetailTests, PlainTextJournalTests, PlainTextReporterTests, ReporterWaitTests, RunLoopTests, SnapshotAnswerTests, StopTests, TaskContextTests, TaskCountsTests, WaitUntilAsyncTests, WaitingTests, WarningTests; e.g. CheckpointTests 24/2, PlainTextReporterTests 16/12, StopTests 2/12). The standard requires `ScriptedRun` for drains, stops, grace periods, limits, max running tasks and late reporters, and a whole run otherwise, so a file mixing them is expected [inferred]; whether each `RunAsync` test in those files is about one of the listed subjects was not checked test by test [not covered].

### (b) Controlling time

| Approach | Core | Spec | Tst | Batch |
|---|---|---|---|---|
| `new FakeTimeProvider` | 94 refs/20 files | 5/3 (+ DisplayRun owns one, exposed as `display.Clock`) | 3/2 | 0 |
| `FakeTimeProvider.Advance` (`clock.`, `fake.`, `reporterClock.`, `display.Clock.`, `runClock.`) | 82 | 24 | 0 | 0 |
| `ScriptedRun.Advance` | 6 (FailedJournalWriteTests.cs:36, :83, :122; GracePeriodTests.cs:39, :43; JournalListingTests.cs:98) | 0 | 4 (ScriptedRunTests.cs, 3 `scripted.` + 1 `probe.Scripted.`) | 0 |
| `InstantClock` | **0** | **0** | 21 / 5 files (mostly the clock's own tests) | 3 (BatchTasksTests.cs:28, :51, :84) |
| `TimeProvider.System` explicit | 1 (ArgumentTests.cs:40, asserting the default) | 0 | 0 | 0 |
| default clock (no `TimeProvider` in options) | not counted [not covered] | | | |

Dominant in Core and Spectre: `FakeTimeProvider` in the options, advanced on the test thread. `ScriptedRun.Advance` (the run's own clock) is the minority: 6 sites in 3 Core files, all of which also construct a `FakeTimeProvider`. [verified] `InstantClock`, the standard's "clock in `Dagline.Testing`" for tests where time is not the subject, is never used by Core or Spectre tests. [verified]
Mixed: Testing.Tests TaskHarnessTests.cs (FTP :147, :191; InstantClock :182) and TaskHarnessStopTests.cs (FTP :427; InstantClock :468): these test the harness under each clock [inferred]. ScriptedRunTests.cs uses ScriptedRun.Advance and InstantClock (:179, :405).

### (c) Holding a body

| Approach | Core | Spec | Tst | Batch |
|---|---|---|---|---|
| `PausedBody` | 190/34 | 72/13 | 0 | 0 |
| `StoppedBody` | 24/9 | 2/1 | 0 | 0 |
| inline `new TaskCompletionSource` (in a test or private test class) | 21 lines / 11 files | 3/3 (DisplayRun.cs:175, ScriptedConsole.cs:45, WorkingAndWaitingTests.cs:253) | 18/4 | 0 |
| `Task.Delay(Timeout.Infinite…, token)` as a hold until stopped | 3 (CheckpointTests.cs:49, ContinueTests.cs:136, SnapshotAnswerTests.cs:161) | 1 (DrawingFailureTests.cs:137) | 1 without provider (InstantClockRunTests.cs:141) + 6 with provider (ScriptedRunTests.cs:37; TaskHarnessStopTests.cs:190, :329, :355, :454) | 0 |
| `ManualResetEventSlim` (blocking) | 3 (GracePeriodTests.cs:302/307, ReporterWaitTests.cs:461/495, SchedulingTests.cs:8/14) | 0 | 0 | 0 |
| `SemaphoreSlim` | 0 | 0 | 0 | 0 |

Dominant: `PausedBody`. Testing.Tests never uses `PausedBody` (it does not reference TestSupport for this) and uses inline TCS throughout. [verified counts; reason inferred]
Inline TCS sites in Core (all): CheckpointSaveTests.cs:244; CheckpointTests.cs:312; MessageAndDetailTests.cs:104-105; PlainTextReporterTests.cs:929; ReporterStopTests.cs:143; ReporterTests.cs:277, :390; ReporterWaitTests.cs:388, :462-463; RunLoopTests.cs:93-97, :461; TaskContextTests.cs:64; WaitUntilAsyncTests.cs:314; WarningTests.cs:165-166. Several are inside private reporter classes (below), not bodies. [verified]
Files mixing 2+ hold approaches (Core): GracePeriodTests (PausedBody, StoppedBody, MRES), ReporterWaitTests (PausedBody, MRES, TCS), RunLoopTests (PausedBody, 5 TCS), CheckpointTests (PausedBody, TCS, infinite delay), SnapshotAnswerTests (PausedBody, infinite delay), PlainTextReporterTests, TaskContextTests, WaitUntilAsyncTests, DrainTests, JournalListingTests, StopTests, ReporterStopTests; Spectre SummaryTests (PausedBody + StoppedBody). PausedBody+StoppedBody together is a natural pair [inferred]; the TCS/MRES/infinite-delay mixes are the inconsistent ones.

### (d) Observing

| Approach | Core | Spec | Tst | Batch |
|---|---|---|---|---|
| `RecordingReporter` | 230/46 | 0 | 1/1 | 0 |
| `PausedReporter` | 3 (all ReporterTests.cs:13, :212, :249) | 0 | 0 | 0 |
| private reporter classes | 10 | 3 | 1 | 0 |
| `StringWriter` capture | 35 / 2 files (PlainTextJournalTests, PlainTextReporterTests) | 9 / 2 (ChoosingTests, DrawingFailureTests) | 0 | 0 |
| `DisplayRun` screen (`TestConsole`/`Screen`) | 0 | 14 files | 0 | 0 |
| `TaskHarness` outcome | 0 | 0 | 3 files | 1 |

Private reporter classes (all 14): Core: FailedJournalWriteTests.cs:477 `ReporterThatFailsAtTheEnd`; ReporterStopTests.cs:139 `HeldReporter(string holdsOn)`; ReporterTests.cs:325 `OverlapCountingReporter`, :354 `FailingReporter`, :386 `WeaklyWatchingReporter`; ReporterWaitTests.cs:384 `HeldReporter(string holdsOn)`, :414 `CurrentCheckingReporter`, :456 `BlockingReporter`; RunLoopTests.cs:409 `ContinuingReporter`, :459 `HeldReporter`. Spectre: DisplayRun.cs:159 `HandledLines`, :173 `HeldReporter(inner, holdBefore)`; DrawingFailureTests.cs:131 `StuckBefore`. Testing.Tests: InstantClockRunTests.cs:135 `HeldUntilDroppedReporter`. [verified]
Duplication: four classes named `HeldReporter` hold a reporter call until released, beside the shared `PausedReporter` in TestSupport (used by one file). ReporterStopTests.cs:139-160 and ReporterWaitTests.cs:384-406 are near-identical text (same fields, `Release`, `OnEventAsync` body; the latter adds `Throw`). [verified] Their TCS is created without `RunContinuationsAsynchronously` (so the release continues on the pump thread, per the RunLoopTests.cs:458 summary), while PausedReporter uses `RunContinuationsAsynchronously` and `WaitAsync(cancellationToken)` (PausedReporter.cs:13-14, :66). That difference may be why PausedReporter is not reused under ScriptedRun [inferred].

### (e) Making journals

| Approach | Core | Spec | Tst | Batch | Sup |
|---|---|---|---|---|---|
| `QuickJournal.New/Continue` | 11 + 4 = 15 / 6 files | 0 | 0 | 0 | (defines it) |
| direct `Journal.New(` (pattern `(^|[^k])Journal\.New\(`) | 107 | 8 | 0 | 0 | 1 real + 3 in doc comments |
| direct `Journal.Continue(` | 83 | 3 | 0 | 0 | |
| …of which pass a durability on the same line | 8 New + 7 Continue | 0 | — | — | |
| `TemporaryDirectory` | 136/18 | 8/4 | 0 | 0 | defines it |
| `Directory.CreateTempSubdirectory` | 0 | 0 | 0 | 3 (BatchTasksTests.cs:24, :46, :81) | |
| `Path.GetTempPath` | 0 | 0 | 2 (TaskHarnessTests.cs:198, :247: asserting where the harness put its journal) | 0 | TemporaryDirectory.cs:12 |

Observation: CODING_STANDARDS _Tests_ says "A test that runs on a real journal and is not about durability chooses `JournalDurability.HandedToOperatingSystem`, through `QuickJournal`". The dominant approach is the opposite: about 175 direct `Journal.New/Continue` calls in Core (17 files) and 11 in Spectre (4 files: AsciiTests, GroupsTests, HeaderTests, SummaryTests) take the default `FlushedToDisk` (Journal.cs:61, :113), against 15 `QuickJournal` calls. [verified counts; multi-line calls may hide a few more durability arguments] Files using both: CheckpointSaveTests, CheckpointTests, FailedJournalWriteTests, JournalListingTests, PlainTextJournalTests. [verified] Only one test carries `[NotInParallel(DiskHeavy.Key)]` (KilledProcessTests.cs:8); the durability tests in JournalDurabilityTests.cs (9 direct calls) are not marked. [verified grep; whether they flush "many times" not checked]
The batch sample's tests use `Directory.CreateTempSubdirectory` (a consumer has no TestSupport) [inferred: intended].

### (f) Building graphs

`new GraphBuilder(`: Core 432/59, Spectre 64/13, Testing.Tests 17/2, Batch 0 (uses `TaskHarness.For` on the sample's named bodies). Graph helper methods (all): CheckpointSaveTests.cs:214 `OneTask`; EndingEarlyTests.cs:343 `Chain(PausedBody)`; KilledProcessTests.cs:186 `Build(Phase)`; ReporterStopTests.cs:123 `Chain()`; ReporterWaitTests.cs:369 `Chain(PausedBody?)`; RunLoopTests.cs:378 `Chain()`. Four private `Chain` helpers in four files, each a different 2- or 3-task chain (e.g. RunLoopTests: prepare→load(Yield)→publish; ReporterWaitTests: prepare→load). Dominant: inline. [verified]

### Real time, repetition, parallelism

- Suite timeout: assembly-wide `[Timeout(30000)]` from tests/Directory.Build.props:24-30. [verified]
- Explicit `[Timeout(5_000)]`: 3, FailureTests.cs:134, :166, :183, with a `//` reason at :131. [verified]
- Explicit 30 s real-time waits inside tests (beside the suite timeout): DrawingFailureTests.cs:115 `restored.WaitAsync(30s)`; InstantClockRunTests.cs:107, :110 `WaitAsync(30s)`; GracePeriodTests.cs:307 `callbackMayEnd.Wait(30s)` in a token callback (`//` reason :299-301); SchedulingTests.cs:14 `publishStarted.Wait(30s)` (`//` reason :13). All bound a wait that ends on a signal, none sleeps. [verified]
- `WaitAsync(cancellationToken)` (test's own token): FailureTests.cs:144, :173, :189; DisplayRun.cs:185; PausedReporter.cs:66. [verified]
- `Task.Delay` with no provider and a finite span: 0 in tests. `Thread.Sleep`: 0. `[Repeat`: 0. [verified]
- Loops repeating a run: 1, TaskContextTests.cs:55-59 (50 repeats, a thread-safety test, sanctioned with a `//` reason :53-54). KilledProcessTests loops over cuts of one journal (deliberate, per _Journals are real files_). [verified]
- `Task.Run` in tests: ScriptedRunTests.cs:206, :392 (testing a body that hops threads); TaskContextTests.cs:65 (the thread-safety test). [verified]
- `[NotInParallel`: 1 use (KilledProcessTests.cs:8). [verified]

---

## Not covered
- Per-test check that each `Runner.RunAsync` test in a mixed file is not one the standard requires to be scripted.
- Count of runs using the default (system) clock.
- `BannedSymbols.Console.txt` contents.
- `docs/` statements on these topics; benchmarks; samples other than Batch.Tests.
- Whether JournalFile.cs:71's creation time and the run-start event time can differ.
