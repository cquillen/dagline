# S2: run loop and run lifecycle (module scan, steps 4, 7, 9)

Snapshot: e400198 (detached). All paths relative to `src/Dagline/` unless stated. Line numbers are file-local.

## How I searched

- Read in full: every file in `Loop/` (15 files, 2,580 lines), plus Run, Runner, RunSettings, RunOptions, RunConfigurationException, RunResult,
  RunOutcome, RunOutcomeExtensions, ConsoleStop, CancellationSources, StopRequester, StopState, DrainState, GracePeriodRules, ClockWaitRules,
  OnThePool, Continuation, ChunkedList (slice total 3,982 lines). Also read `LimitSizes.cs`, ADR 0015 (incl. amendments), `GLOSSARY.md` _Avoid_ lists.
- Usages: `grep -rlw <Type> src` (excluding the type's own file) and `grep -rlw <Type> tests samples benchmarks`. Counts include `<see cref>` doc
  mentions; `RunLoop` also collides with the method name `IRunHost.RunLoop(Action)`, so ManualHost/Inbox/ThreadPoolHost hits are the method, not the class.
- StepCore purity: `grep -nE "await|async|Task<|Thread|TimeProvider|GetUtcNow|DateTime(Offset)?.(Now|UtcNow)|Interlocked|Volatile|lock|Environment\.|Timer|CancellationToken"` on StepCore.cs.
- Closed-set sites: `grep -rnE "InputKind\.[A-Za-z]+"`, `"EffectKind\.[A-Za-z]+"`, `"RunOutcome\.[A-Z]"` over `src` excluding `///`; `NodeStatus\.[A-Z]` over the slice only.
- Residue: `git show --name-only --diff-filter=D e400198` (names #159 deleted), then grep of those names over src/tests/samples/benchmarks/docs;
  grep for `JournalRecorder|RunSteps|RunShell|engine switch|old engine|new engine|TaskInstance`; `lock (|Lock |Interlocked|Volatile` in `src/Dagline/*.cs` outside `Loop/`.
- History comments: `grep -nwiE "used to|instead of|no longer|old engine|previously|formerly|legacy|anymore| was "` over the slice, each hit read.
- `git log --oneline -- <file>` for each slice file.

## A. Structure

### Types (lines; one line each; used by)

| Type | Lines | What it does | Used by (src, non-self) |
|---|---|---|---|
| `StepCore` | 996 | Every decision of one run: `Apply(input, now)` → ordered `Effect` list; owns task instances, ready set, slots, held, roll-up, snapshots, life | RunLoop (constructs); tests: StepCoreEffectTests (13 tests), SlotTryTests (2) |
| `RunLoop` | 421 | The one loop: reads inbox, calls core, carries out effects; owns timers, journal file, tasks' CTS, result TCS, reporter-wait phase | Run |
| `Inbox` | 131 | Many-writer/one-reader `ConcurrentQueue<Input>` + custom awaiter that hands the continuation to the host | RunLoop, LoopTaskRun |
| `Input` / `InputKind` | 164 | 16-kind record struct with one `object? Payload` and typed cast accessors | Inbox, RunLoop, StepCore, LoopTaskRun |
| `Effect` / `EffectKind` | 104 | 9-kind record struct, 9 positional fields (union-by-nullable-fields) | StepCore, RunLoop |
| `HostedDelivery` + `HostedReporter` | 268 | Per-reporter queue, delivery via host, drop on throw / wait-over, counts finishes | RunLoop |
| `IRunHost` (public) | 57 | Seam: RunLoop, StartBody, DeliverToReporter, Signal, CompletionOptions (5 members = ADR's "five things") | 2 implementations: ThreadPoolHost, Dagline.Testing ManualHost |
| `ThreadPoolHost` | 24 | App host, stateless singleton | Runner |
| `CurrentSnapshot` | 106 | Volatile published snapshot + lays live progress samples over it on read; `ISnapshotSource` | RunLoop, LoopTaskRun (and handed to reporters via RunStarted) |
| `LoopTaskRun` | 112 | What a `TaskContext` calls: posts inputs or writes samples; computes kept detail lines | RunLoop (constructs), TaskContext, WaitingScope |
| `CheckpointSave` | 35 | Text + TCS answer; refusal message factory | Inbox, Input, Effect, RunLoop, StepCore, TaskInstance |
| `TaskCheckpoints` | 28 | Volatile string-per-task cell the loop writes, contexts read | RunLoop, LoopTaskRun |
| `TaskSample` (+ `ProgressSample`, `CountsBeyondKept`) | 186 | Lock-guarded per-task progress and beyond-kept counts; decides kept vs counted | TaskSamples, TaskInstance |
| `TaskSamples` | 25 | Array of `TaskSample` by position, two indexers | StepCore, RunLoop, LoopTaskRun, CurrentSnapshot, SnapshotTaker |
| `UnmetDependencies` | 121 | Dependency propagation: unmet counters, `Settled`, `Failed` (blocking BFS) | StepCore only |
| `Run` (public) | 129 | Handle: Drain, Stop, Current, Result; `Run.Start(graph, options, host, ct)` wires everything | Runner, ConsoleStop, Testing ScriptedRun |
| `Runner` (public static) | 174 | `Start` = `Run.Start` on ThreadPoolHost; `RunAsync` = `Start(...).Result`; ~120 lines of behavioural doc | apps |
| `RunSettings` | 44 | Validates options (`From`) into sizes, grace, clock, reporter wait | Run, RunLoop, StepCore; 2 test files |
| `RunOptions` (public) | 170 | Init-only options with null-guarding setters | — |
| `RunConfigurationException` (public) | 33 | List of problems | RunSettings |
| `RunResult` (public) | 47 | Outcome, final snapshot, reporter errors, journal error | RunLoop |
| `RunOutcome` / `RunOutcomeExtensions` (public) | 24 / 25 | 4-value enum; `ToExitCode` switch | — |
| `ConsoleStop` (public) | 191 | Ctrl+C → drain, 2nd Ctrl+C / SIGTERM → stop; lock-guarded counter | apps; Spectre StopBanner (doc ref); 4 test files |
| `CancellationSources` | 15 | `CancelLettingCallbackFaultsGo` extension | ThreadPoolHost only (1 caller) |
| `StopRequester` / `StopState` / `DrainState` (public) | 11 / 33 / 13 | Who stopped; facts of a stop; facts of a drain (one property) | StepCore, Snapshot, SnapshotChange, events, PlainTextLines, StopBanner |
| `GracePeriodRules` | 17 | `ProblemWith` and `IsUnlimited` forward to ClockWaitRules; `DeadlineFrom` | StepCore, PlainTextLines, RunSettings |
| `ClockWaitRules` | 32 | Allowed range of a timer wait; `IsUnlimited` | GracePeriodRules, RunLoop, RunSettings |
| `OnThePool` | 10 | `ThreadPool.UnsafeQueueUserWorkItem` wrapper | ThreadPoolHost only (1 caller) |
| `Continuation` | 136 | Decides earlier successes, set-asides (iterative after-walk), journal paths not in graph | StepCore only |
| `ChunkedList<T>` | 100 | Persistent sqrt-chunked list for snapshots | Snapshot, SnapshotTaker |

### StepCore: the 996 lines by responsibility [verified]

| Group | Members (line ranges) | ~Lines |
|---|---|---|
| Class remarks, enums `AfterWrite`/`Life`, 27 fields, ctor, public props, `Life` predicates | 1–194 (remarks 3–34; fields 57–105; ctor 107–156; `Samples`/`Sampled`/`CheckpointOf`/`SlotTries` 158–176; `LifeNow`, `HasEnded`, `HasStopped`, `IsEndingEarly`, `NothingIsRunning` 178–194) | 194 |
| Dispatch | `Apply` 196–276 (13-case switch over `InputKind`, plus write-pending and has-ended guards) | 81 |
| Run start | `Start` 294–304, `EntriesOfTheStart` 306–329, `AfterTheRunStartIsWritten` 331–365 | 72 |
| Settle, blocking, readiness | `BodyEnded` 367–390, `Settle` 460–473, `GiveBackTheSlotsOf` 475–482, `ApplyAndHold` 484–499, `Block` 501–516, `AfterTheSettlesAreWritten` 518–541, `AnnounceSettledGroups` 543–550, `MakeReady` 677–698, `StatusAt` 700–702 | 141 |
| Scheduling (slots/held walk, start records) | `StartWhatFits` 552–624, `AfterTheStartsAreWritten` 626–636, `StartsNotRecorded` 638–660, `NextToTry` 662–675 | 124 |
| End of run (incl. the one outcome decision) | `EndIfDone` 704–722, `AfterTheEndIsWritten` 724–738 | 35 |
| Checkpoint | `SaveCheckpoint` 740–769, `EntryOf` 771–774, `AfterTheSaveIsWritten` 776–782, `SaveNotRecorded` 784–793 | 54 |
| Stop / drain / grace | `Drain` 795–808, `ApplyDrain` 810–814, `Stop` 816–836, `ApplyStop` 838–856, `LetGo` 858–882 | 88 |
| Journal-write protocol (record-last, continuation after write, failure branches) | `Record` 884–899, `Written` 901–935, `Continue` 937–957 | 74 |
| Snapshots / reports / samples | `SnapshotAfter`/`TakeSnapshot` 278–292, `FreezeSampleOf` 392–409, `TakeCountsBeyondKept` 411–424, `CountsBeyondKeptChanged` 426–436, `Report` 438–458, `Apply(task, change)` 959–972, `Publish`/`Hold`/`PublishHeld` 974–984, `ChangeSinceLastEvent` 986–992, `InstanceOf` 994–995 | 118 |

- Journal concerns are spread through every group rather than living in one: `_onAJournal` is tested at 5 sites (121, 495, 615, 731, 891); entries are
  built in `EntriesOfTheStart`, `ApplyAndHold` (497), `StartWhatFits` (619), `EndIfDone` (721), `EntryOf` (771–774); the `AfterWrite` enum (6 values) is
  referenced 15 times and switched twice (`Written` 918, `Continue` 939). [verified]
- Write failure (`_writeFailure`) is read at 6 sites (560, 720, 736, 737, 755, 891) and changes behaviour of scheduling, the end, checkpoint and recording. [verified]
- Life is derived from `_milestones` (179–185) and read through 5 predicates, 16 references in all. [verified]

### Is StepCore free of threads, clocks and awaits? [verified]

- No `await`, `async`, `Task`, `Thread`, `TimeProvider`, `GetUtcNow`, `Interlocked`, `Volatile`, `lock` or timer in StepCore.cs. Time arrives as the `now` argument (209) and is stored in `_now` (28 references).
- It does read ambient process environment: `Environment.UserName` and `Environment.MachineName` at field initialisation (71–72), for `RunStartedEntry` (314–321). This is the only `Environment.` use in `src/Dagline` besides `Environment.NewLine` in ProblemsText.
- Indirectly it touches lock-guarded state that task threads write concurrently: `FreezeSampleOf` (397–409) calls `TaskSample.Freeze()` (TaskSample 159–167, takes `_gate`) and `TakeCountsBeyondKept()` (TaskSample 137–148, may take `_gate`); `TakeCountsBeyondKept` (415–424) does so for every running task at every event (via `ChangeSinceLastEvent` 989). So the core's output (snapshot contents, count changes) depends on what task threads have written at the moment, not only on its inputs. Tests write samples directly (`core.Samples[load].SetCount(...)` StepCoreEffectTests 184, 188, 215, 221, 267). (`_running` mirror of `_sampled`: known, dropped.)
- It carries `CheckpointSave` (holds a `TaskCompletionSource`) in `_saving` (94) and in effects, but never completes it; the loop does (RunLoop 231–247).

### Effects and inputs vs ADR 0015 [verified]

- ADR rule 2 names 7 effects. `EffectKind` has 9: the 7 plus `CloseJournal` (Effect.cs 19) and `MarkCurrentOutOfDate` (44). The 2026-11-28 amendment describes the mark-out-of-date behaviour; `CloseJournal` appears in neither rule 2 nor an amendment.
- `AnswerSave` is one kind encoded three ways by which nullable field is set (Effect.cs 97–103: made / `Refusal` / `JournalError`), and the loop re-splits it (RunLoop 231–247), building the `JournalWriteException` with `Source.Current` in the loop (241).
- `Effect` has 9 positional fields (Effect.cs 71–80); each kind uses at most 4.
- `Input` carries one `object? Payload` with 7 typed cast accessors (Input.cs 130–159); an enum `StopRequester` and `TaskOutcome` (a sealed record) are boxed/cast through it. `StoppedBeforeTheStart` is a type test on the payload (158); `StepCore.Start(bool stopped)` (299) reduces it to a bool and then hard-codes `StopRequester.App` (361), so the payload's requester value is not read.
- `InputKind.Start` doc (Input.cs 6) says it carries "whether a drain and a stop were already asked for"; only a stop is carried.
- Two `InputKind`s (`ReportersDone`, `ReporterWaitOver`) and the post-end reporter-wait phase are handled in the loop, not the core (RunLoop 140–150); `Written` is never posted (RunLoop 152–157).

### Switch / pattern-match sites over closed sets [verified]

- `InputKind`: 1 full switch (StepCore.Apply 230–273, 13 cases, default throws); guards StepCore 221, 904; RunLoop 134, 140, 145; Inbox 90; `Input.IsTimed` (Input.cs 140–141, a 4-kind `is not (...)`); `StoppedBeforeTheStart` (158). Total 9 sites in 4 files; the 16 kinds are dispatched across StepCore.Apply (13), StepCore.Written (1) and RunLoop.RunAsync (2).
- `EffectKind`: 1 switch (RunLoop.CarryOut 190–220, 9 cases, **no default**: an unknown kind is silently skipped, whereas Apply throws) and 1 `is` (RunLoop 268). 2 sites.
- `AfterWrite` (private): 2 switches (StepCore 918, 939).
- `NodeStatus` in the slice: 10 `is` predicates, no switch (StepCore 131, 194, 384, 400, 432, 686, 712, 717, 874; CurrentSnapshot 86). Not counted outside the slice.
- `RunOutcome` over `src`: decided at exactly **one** site, `StepCore.EndIfDone` 717–720 (`Complete`/`Stopped`/`Incomplete`, then `Unrecorded` if `_writeFailure`). Mapped (not decided) at: `ToExitCode` (RunOutcomeExtensions 17–24), `JournalSummary` 21 and 80–82, `JournalEntry.IsOneARunRecords` 121, `PlainTextLines` 118, Spectre `Summary` 34–37 and 58. The loop reads the outcome back from `Source.Current` (RunLoop 162–163), not from the `EndRun` effect. The recorded `RunEndedEntry` takes the pre-override outcome (721): known, dropped (closed journal enum for the end outcome).
- The outcome rule is also restated in prose in Runner.cs remarks (outcome paragraphs), RunOutcome.cs 7–21, RunResult.JournalError remarks, Run.Result remarks. [verified]

### Options validation [verified]

- `RunSettings.From` (RunSettings 24–43) gathers `LimitSizes.ProblemsWith` (max running tasks, sizes, unsized limits), grace period, reporter wait; its doc says "This is the one place the options are checked" (18–19).
- It is not the only check: null-guarding init accessors on `RunOptions` (Limits 44–48, TimeProvider 66–70, Journal 108–112, Reporters 129–133); `Run.Start` null checks (Run 115–117) and `Arguments.ThrowIfAnyNull(reporters)` (120); `options.Journal.Open(...)` (123) is where journal choice errors surface. `RunSettings` carries neither reporters nor journal; Run.Start reads both from `options` directly. `ReporterWait` is an init property rather than positional (RunSettings 15). 1 construction site (`From`).
- `LimitSizes.For` must follow `ProblemsWith` (`given[name]` would throw `KeyNotFoundException` otherwise, LimitSizes 50–54); `Given(options)` is computed twice. StepCore then rebuilds a string-keyed `_limits` dictionary from `LimitNames.Zip(Sizes.Limits)` (125–127) for `RunStartedEntry`.
- Doc drift: `RunConfigurationException` remarks (8–10) and `Problems` order (28–30) omit the reporter wait; Runner.Start remarks paragraph at Runner 36–39 omits it too, while the `<exception>` doc at Runner 125–127 includes it. RunOptions remarks say `Runner.RunAsync` refuses (20, 32, 95) while RunOptions.ReporterWait says `Runner.Start` (159).

### Direction, leakage, wiring

- Policy → detail: StepCore → `Environment` (71–72) and → lock-guarded `TaskSample` (above). Everything else in StepCore is pure data (Graph, JournalFold, entries). RunLoop is the detail side (clock, timers, journal file, CTS, host). [verified]
- Public types in the slice: `IRunHost`, `Run`, `Runner`, `RunOptions`, `RunResult`, `RunOutcome`, `RunOutcomeExtensions`, `RunConfigurationException`, `ConsoleStop`, `StopRequester`, `StopState`, `DrainState`. `IRunHost` and `Run.Start(…, IRunHost, …)` are the ADR 0015-named seam for Dagline.Testing. No internal type leaks through a public signature found. [verified]
- Wiring is a three-level chain, no composition root: `Run.Start` (validation, journal open, `new RunLoop`) → `RunLoop` ctor (constructs Inbox, HostedDelivery, TCS, TaskSamples, CurrentSnapshot, StepCore, TaskCheckpoints, LoopTaskRun; RunLoop 63–81) → `StepCore` ctor (Continuation, Slots, HeldTasks, UnmetDependencies, TaskInstance[], RollUp, SnapshotTaker; StepCore 117–156). `TaskContext` is `new`ed per body in `RunLoop.StartBody` (304). [verified]
- The continuation rule is split: `Continuation` decides earlier successes and set-asides; the StepCore ctor reads each task's checkpoint from the fold (139) and builds `SnapshotJournal` from Continuation's fields (149–154). [verified]
- The grace period is held twice (StepCore `_gracePeriod` 69, RunLoop `_gracePeriod` 42); "unlimited" is tested at StepCore 850 and again at RunLoop 343 (the latter also serves the reporter wait). [verified]
- Two homes for a task's checkpoint: `TaskInstance.Checkpoint` (core) and `TaskCheckpoints` (loop-written, context-read), synchronised at StepCore 780 and RunLoop 245. [verified]
- Cycles: StepCore ↔ CurrentSnapshot only via `ISnapshotSource` passed in; Inbox ↔ IRunHost (Inbox calls host.RunLoop, host runs the loop that reads Inbox): by design. No type-level cycle found. [inferred]

### Shallow / pass-through types (count: 7)

1. `OnThePool` (1 line, 1 caller). 2. `CancellationSources` (1 method, 1 caller). 3. `GracePeriodRules` (2 of 3 members forward to ClockWaitRules; 3 caller files). 4. `TaskSamples` (array + 2 indexers). 5. `ThreadPoolHost` (each member one call; but it is a real second IRunHost implementation). 6. `Run` (Drain/Stop/Current forward to RunLoop; by ADR 0016 the public handle). 7. `Runner` (two one-line forwards to Run.Start; public entry). [verified]
- Carrying weight: `Continuation` (iterative KeepRule walk), `UnmetDependencies`, `ClockWaitRules` (the one range rule, 2 waits), `ChunkedList`, `HostedDelivery`, `Inbox`, `TaskSample`, `CurrentSnapshot`. `DrainState` (one property) and `StopState` are public snapshot shapes (`Snapshot.Drain`/`.Stop`); `StopRequester` is a 2-value public enum used by events, snapshot, PlainTextLines and Spectre. [verified]
- Dumping grounds: none in the slice; `*Rules` types each hold one concept. [verified]

### Size / shape limits

- Over ~200 lines: StepCore 996, RunLoop 421, HostedDelivery 268. [verified]
- Methods over 40 lines: `StepCore.StartWhatFits` 558–624 (67), `StepCore.Apply` 209–276 (68, a dispatch switch), `RunLoop.RunAsync` 120–177 (58), `StepCore` ctor 117–156 (40). [verified]
- More than 4 params: `StepCore` ctor (5), `RunLoop` ctor (5), `LoopTaskRun` primary ctor (5), `Effect` (9), `StopState` ctor (4). [verified]
- Bool parameter selecting behaviour: `StepCore.Start(bool stopped)` (299). [verified]
- Test-only surface with 0 production callers: `StepCore.SlotTries` (176; used by SlotTryTests 73), StepCore ctor optional `samples` (117; every test omits it, RunLoop passes it), `ConsoleStop.Unhooked` (125, "for the shared test support alone"), `ConsoleStop.CtrlCPressed`/`SigtermReceived` internal for tests. [verified]

## B. Accretion residue

- Old lock-based engine: none of the 11 files #159 deleted (`DrainSignal`, `JournalRecorder`, `ReporterDelivery`, `ReporterQueue`, `RunSteps`, `Step`, test-support clocks/reporters) is referenced in src/tests/samples/benchmarks; `DrainSignal` remains only in ADR 0016's context paragraph (history, appropriate there). No "run shell", "engine switch", "old/new engine" strings. [verified]
- `TaskInstance` (398 lines, from #85/#86) survives: used by StepCore (instances array) and SnapshotTaker only. Not reviewed here (see not covered). [verified]
- No leftover monitor locks in loop-only types: outside `Loop/`, sync primitives appear only in ConsoleStop (console thread), WaitingScope (Interlocked, task thread), PlainTextReporter (reporter vs its timer); JournalFile/JournalLock hits are the lock *file*. Inside `Loop/`, sync is only in cross-thread types (Inbox, HostedDelivery, TaskSample, TaskCheckpoints, CurrentSnapshot). [verified]
- All 15 `Loop/` files have exactly one commit (#159); no layered history. [verified]
- History-narrating comments: 0 found. Every hit of the grep describes behaviour ("no longer keeps", "was dropped"). [verified]
- Duplicate logic: outcome decided once; grace "unlimited" checked twice (above); limit dictionary re-mapped twice (LimitSizes.Given ×2, StepCore 125–127). [verified]
- Fallbacks protecting no production caller: StepCore `samples ?? new TaskSamples(graph)` (133) exists for tests. `CarryOut` has no default. [verified]
- Known, dropped (fact only): Inbox `Wake`/fence (Inbox 96–129, the fence skip); `Record` skips after a failure (891, write skipped after failure); `RunEndedEntry` outcome (721); `_running` (76) vs SnapshotTaker `_sampled`; one write per record, no batched flush (ADR 0015 consequences line).

## C. State and side effects

- StepCore runs without file system, network, clock, threads (tests construct it directly with `UnreadSource`, 15 tests in 2 files of 498 `[Test]` in Dagline.Tests), except for Environment reads and the lock-guarded samples. [verified]
- Shared mutable state and its synchronisation [verified]:
  - `Inbox`: `ConcurrentQueue`; `_waiting` via `Interlocked.Exchange` (98, 122); `_closed` volatile + `Interlocked.MemoryBarrier` (20, 35, 75).
  - `HostedDelivery._unfinished`: `Interlocked.Decrement` (HostedDelivery 83); `_done` written by loop before `Complete`, read by reporter threads after decrement.
  - `HostedReporter`: `Lock _gate` around queue/flags; `host.Signal` called outside the gate.
  - `TaskSample`: `Lock _gate` + `Volatile` reads of version and counts.
  - `TaskCheckpoints`: `Volatile.Read/Write` per cell.
  - `CurrentSnapshot`: `volatile _publication` (one reference pairs snapshot + positions) and `volatile _lastRead` (racing readers may both compute; benign).
  - `ConsoleStop`: `Lock _gate`.
  - `RunLoop` fields: loop-turn only, except `_hearsTheStop` set in `Start` before the first turn (106–109) and the initial `Source.Publish` in the ctor (80) on the starting thread.
  - Statics: `ThreadPoolHost.Instance` (stateless), static `Input`/`Effect` singletons (immutable). No `AsyncLocal`/`[ThreadStatic]`.
- Temporal coupling [verified]:
  - Core: while a write is pending only `Written` is accepted (enforced at runtime, StepCore 904–907).
  - Core: every `Publish` effect's `SnapshotAfter` must be called, in order (doc 278–281); `TakeSnapshot` requires all published snapshots built first (285–287); `StartsNotRecorded` takes held changes unpublished to keep the order (645–648).
  - Core: the returned effects list and entries list are valid only until the next `Apply` (197–198).
  - `LifeNow` must not be read before Start is applied (178).
  - `HostedDelivery.Errors` valid only after done (HostedDelivery 30–34); `Complete` must precede `Finished` reaching zero (the +1 at ctor).
  - `LimitSizes.For` after `ProblemsWith`.
  - `RunLoop` ctor publishes the initial snapshot before `Start`; `Start` registers the token before the first turn.
- Cross-cutting error handling: 7 catch sites in RunLoop/HostedDelivery, each with its own comment: RunAsync fault (165), Write `when FileSystemFailure.Is` (256), RunBodyAsync (322), StartTimer refusal (352), LetGoOf timer (382), LetGoOfTheJournal (399), HostedReporter.DeliverAsync (HostedDelivery 172). Cancellation: one tasks' CTS signalled via host; reporters each own a CTS. [verified]

## Glossary

- ADR 0015's working terms (inbox, input, effect, step core, sample, loop) are not in `GLOSSARY.md` (57 terms listed). [verified]
- `Input` is an _Avoid_ synonym for **Dependency** (GLOSSARY 37); the loop uses it for a different concept. [verified]
- `HostedReporter._finished`/`Finished()` and `InputKind.ReportersDone` use "finished"/"done" for a reporter, while **Finished** is the glossary term for a journal (243) and "done, finished" are _Avoid_ for **Settled** (49). [verified]
- `DrainState`/`StopState`: "State" is _Avoid_ for **Status** and **Snapshot**; here it names neither. [verified]
- `StopRequester.App` doc (StopRequester 6) says only "by cancelling the CancellationToken it passed to Runner.RunAsync"; `Run.Stop()` also uses `App` (Run 88). [verified]

## Not covered

- `TaskInstance.cs` (398 lines), `SnapshotTaker`, `RollUp`, `Slots`, `HeldTasks`, `TaskContext`, `WaitingScope`, `JournalFile`: read only where StepCore/RunLoop call them (other slices).
- `Dagline.Testing` `ManualHost`/`ScriptedRun` beyond confirming they implement/use `IRunHost` and `Run.Start`.
- Did not read the test bodies beyond the StepCoreEffectTests method names and the `new StepCore(` lines.
- Correctness of the memory-ordering arguments was not proven, only listed.
