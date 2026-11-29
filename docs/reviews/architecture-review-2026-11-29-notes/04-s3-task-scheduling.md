# S3 Task side and scheduling: module scan notes

Snapshot: a checkout of `main` at e400198. Read-only; nothing built.

## How I searched

- Read in full: `src/Dagline/{TaskContext,TaskInstance,TaskChange,TaskOutcome,FailureKind,ReportedFailureException,WaitingScope,HeldTasks,Slots,SlotsAnswer,BlockedTasks,LimitSizes,LimitUse}.cs`, plus `Loop/LoopTaskRun.cs`, `Loop/TaskSample.cs`, `Loop/TaskSamples.cs`, `Loop/TaskCheckpoints.cs`, `TaskBody.cs`, `LineBreaks.cs`, `src/Dagline.Testing/TaskOutcome.cs`.
- Read in part: `Loop/StepCore.cs` (fields 57-158, input switch 225-272, 360-516, 545-700, 740-790, 860-890), `Loop/RunLoop.cs` 300-410, `JournalEntry.cs` 84-109.
- Usages: `grep -rlE "\b<Type>"` over `src tests samples benchmarks --include=*.cs` for each of the 13 types.
- Catch sites: `grep -rnE "catch( \(Exception|$| \{| when)" src --include=*.cs` (all of `src/`, 28 hits).
- Volume limit: `grep -rn "TaskSample.Kept|\bKept\b"` and `grep -rn "\b100\b"` over `src`, excluding `///`.
- Cancellation rule: `grep -rnE "OperationCanceledException|OnceStopped|EndedByCancellation|HasStopped" src`.
- Line normalisation: `grep -rn "LineBreaks\." src`.
- History comments: grep of `now|instead of|used to|old engine|was|no longer|rather than` over the 13 files; `git log --oneline` of TaskInstance, HeldTasks, Slots; `git show e400198 -- src/Dagline/TaskInstance.cs`.
- Glossary: `GLOSSARY.md` terms and `_Avoid_` lines.

## A. Structure

### What each type does

| Type | Lines | Does | Used by (src) |
|---|---|---|---|
| `TaskContext` (public) | 498, of which ~85 are code | The task body's handle: identity, clock, token, reports, wait scopes, `WaitUntilAsync`, `StatusOf`, checkpoint read/save. Every member validates arguments, then forwards to `LoopTaskRun`. | `RunLoop.StartBody` (constructs, RunLoop.cs:304), `TaskBody`, Testing `TaskHarness` |
| `TaskInstance` | 398 | Loop-owned mutable record of one task in one run: status moves, message/detail/warnings/omitted counts, waiting scope count, reported-failure flag, progress copy, checkpoint; builds `NodeSnapshot` on demand and returns `TaskChange`s. | `StepCore` (only owner), `SnapshotTaker` (Record/ToNodeSnapshot, SnapshotTaker.cs:72,94) |
| `TaskChange` | 10 | `(NodeSnapshot? Task, RunEvent? Event)` result of one instance operation. | `StepCore`, `RollUp`, `TaskInstance` |
| `TaskOutcome` (internal) | 91 | Settle verdict: status + failure kind + blocked-by + replacing message/added detail; reads an escaped exception once; `OnceStopped()`. | `RunLoop` (makes Succeeded/UnexpectedFailure), `Input` (payload), `StepCore`, `TaskInstance`, 2 tests |
| `FailureKind` (public enum) | 11 | Reported / Unexpected. | NodeSnapshot, JournalEntry, PlainTextLines, Spectre Summary, Testing |
| `ReportedFailureException` (public) | 35 | Exception returned by `Fail` for the body to throw; carries the call's message and split lines. Has no role in deciding the outcome. | `TaskContext` only (src); 1 test file |
| `WaitingScope` | 26 | `IDisposable` that posts one close, once (Interlocked). | `TaskContext` only |
| `HeldTasks` | 242 | Index of ready tasks turned away by a full limit, grouped by limit set, so a walk offers a held task only when every limit has room (#82 linear-cost fix). Nested `LimitSets` interns limit sets. | `StepCore` only |
| `Slots` | 130 | Slots in use of the max running tasks and of each limit; `Take`/`GiveBack`; `FullLimitAmong`; tally copy for snapshots; `Tries` counter for a test. | `StepCore`, `HeldTasks`, `SnapshotTaker` |
| `SlotsAnswer` | 14 | Took / LimitFull / MaxRunningTasksReached. | `Slots`, `StepCore` |
| `BlockedTasks` (public) | 82 | Snapshot summary: per failed cause, the blocked tasks and their highest wholly-blocked roots. Computed lazily from snapshot nodes. Not a scheduling type: it is a view over a `Snapshot`. | `Snapshot.cs:215`, PlainTextLines, PlainTextReporter, Spectre Summary |
| `LimitSizes` | 67 | Validates and reads `RunOptions` max running tasks + limit sizes into graph order. | `RunSettings`, `Slots` (and via `settings.Sizes` in StepCore) |
| `LimitUse` (public) | 35 | Size + in-use pair for the snapshot; `AreAllHeld` (`inUse >= size`) is the one fullness rule. | `Slots`, `Snapshot`, `SnapshotTaker`, Spectre Header |

### Direction [verified]

- Task side: `TaskContext` -> `LoopTaskRun` (concrete class, no interface) -> `Inbox` / `TaskSample` / `TaskCheckpoints` / `CurrentSnapshot`. The public type depends on a concrete loop-internal class (TaskContext.cs:60, 63). The scripted run of Dagline.Testing reaches the same `LoopTaskRun` through `IRunHost`; there is no second implementation of "the run as the context sees it".
- Scheduling: `StepCore` -> `Slots`, `HeldTasks` -> `Slots`; `LimitSizes` and `LimitUse` are leaves. No I/O, clock or threads in `Slots`, `HeldTasks`, `LimitSizes`, `LimitUse`, `TaskInstance`, `TaskOutcome`, `TaskChange`, `BlockedTasks`.
- Policy touching detail: `TaskOutcome.UnexpectedFailure` invokes consumer code (virtual `Message`/`StackTrace`) behind a catch-all (TaskOutcome.cs:78-90), deliberately. `TaskContext.CheckUntilDone` awaits `Task.Delay` on the run's `TimeProvider` with `ConfigureAwait(true)` because of the host (TaskContext.cs:481-489); this is the only place in the slice that knows the run's host affects continuations.
- `TaskInstance.CheckpointChangeRefusal` builds its exception through `CheckpointSave.RefusalOf` (Loop) (TaskInstance.cs:314-316): a core-model type reaching into a loop type for the error text.

### Cycles [verified]

- `TaskContext` <-> `LoopTaskRun`/`WaitingScope`: `WaitingScope` holds `LoopTaskRun`; `TaskContext` creates `WaitingScope`. Not a cycle in types beyond that.
- `HeldTasks` and `Slots` reference `StepCore` only in doc comments. `TaskSample.Kept` (Loop) is read by `TaskInstance` (root folder) at 3 sites, so the root-folder model depends on a Loop type for a domain constant.

### Type leakage [verified]

- No file/stream/JSON/Spectre types in the slice. `System.Threading.Lock` only in `TaskSample` (outside the slice). `LimitUse` has an internal ctor and internal `AreAllHeld`: public record carrying engine rule.
- `Slots.Tries` (Slots.cs:30) exists only for a test (`SlotTryTests`, 2 tests) via `StepCore.SlotTries` (StepCore.cs:176): a production counter incremented on every try for a test seam.

### Wiring [verified]

- `Slots`, `HeldTasks`, `TaskInstance[]`, `TaskSamples` (unless injected), `RollUp`, `SnapshotTaker` all constructed in `StepCore` ctor (StepCore.cs:113-157). `TaskContext` constructed in `RunLoop.StartBody` (RunLoop.cs:304). `TaskCheckpoints` constructed in `RunLoop` ctor from `_core.CheckpointOf` (RunLoop.cs:76). One composition point per object; no statics besides the `TaskOutcome` singletons.

### Shallow / pass-through layers [verified]

Counted 3:
1. `TaskContext`: 13 public members, all of which validate and forward one call to `LoopTaskRun` (exceptions: `WaitUntilAsync`/`CheckUntilDone` hold a real loop; `Fail` also builds the exception; `SaveCheckpointAsync` checks the 4,096-byte cap).
2. `LoopTaskRun`: 10 members; 6 are one-line forwards (`SetStatusText`, `SetCount`, `SetMessage`, `OpenWaitingScope`, `CloseWaitingScope`, `CheckpointOf`, `SaveCheckpointAsync`), the rest own the kept/counted split.
3. `StepCore.CheckpointOf` (StepCore.cs:173) forwards to `TaskInstance.Checkpoint`, used once, to seed `TaskCheckpoints`.

So a report crosses TaskContext -> LoopTaskRun -> (TaskSample) -> Inbox/Input -> StepCore.Step switch -> TaskInstance -> TaskChange -> StepCore.Report. Seven hops; adding one new report kind touches `TaskContext`, `LoopTaskRun`, `Input` (kind + factory + accessor + `IsTimed` list, Input.cs:141), `StepCore` switch, `TaskInstance`: 5 files [verified by reading the existing kinds].

### Size and shape [verified]

- Over ~200 lines: `TaskContext` 498 (≈410 lines of XML doc), `TaskInstance` 398 (≈150 doc), `HeldTasks` 242.
- `TaskContext` responsibilities: (a) reporting (5 members), (b) waiting (`BeginWaiting`, `WaitUntilAsync` with its polling loop), (c) dependency status (`StatusOf`), (d) checkpoints (3 members incl. the 4,096-byte rule, TaskContext.cs:58, 437), (e) run identity/clock/token. Five concerns, but the code is thin facade; the bulk is the published API doc. The class-level remarks (lines 9-55) restate rules that also live in `TaskBody` remarks (TaskBody.cs:13-27) and in `CancellationToken` remarks (96-104): the stop/cancel rule is documented in 3 places (TaskContext.cs:96-100, TaskBody.cs:23-25, TaskOutcome.cs:19/65-69).
- `TaskInstance`: 18 mutable fields (TaskInstance.cs:28-47). Responsibilities: status machine; report application; kept/omitted accounting; waiting scope counting; settle composition (reported-failure precedence, end wait then move); checkpoint state; snapshot projection. One "task during one run" concept but seven sub-roles.
- Methods > 40 lines: none in the slice. `StepCore.StartWhatFits` (StepCore.cs:558-622) is ~65 lines and holds the walk.
- Bool parameters selecting behaviour: none in the slice's own methods. `TaskCounts.OfOneTask(Status, waiting:, _isEarlierSuccess)` (TaskInstance.cs:80) takes two bools; `WaitingChanged(..., waiting: true/false, ...)` (291, 339).
- Dumping grounds: none in the slice. `LineBreaks` (outside) is a focused 3-method helper.

## B. Accretion residue

### TaskInstance after #139 [verified]

- Created by #86 as "each task's life in one task instance" for the lock engine. In e400198 it lost `SetStatusText`/`SetCount` (progress moved to `TaskSample`), lost its own `_kept = 100` constant (now `TaskSample.Kept`), and gained `TakeProgress`, `TakeCountsBeyondKept`, `_warningsBeyondKeptTaken`, `_detailBeyondKeptTaken`, `StayReady`, and the checkpoint check split into `CheckpointChangeRefusal`/`IsCheckpointChangedBy`/`ChangeCheckpoint` (git show e400198).
- It is still the single authority for a task's status and outcome fields; it is used only by `StepCore` (plus `SnapshotTaker` for lazy node building). It does not overlap `LoopTaskRun` (which holds no per-task state). It overlaps in four ways with other per-task state:
  1. **Running status**: `TaskInstance.Status` vs `StepCore._running` (HashSet, StepCore.cs:76) vs `TaskSample._frozen` (task side). `_running` is maintained in 3 places (StepCore.cs:408, 596, 654) to mirror `Status == Running`. `_ready` (SortedSet) mirrors `Status == Ready` minus held tasks (584, 656, 694).
  2. **Kept/omitted counts**: the sample counts kept and beyond-kept (`_warningsKept`, `_detailKept`, `_warningsBeyondKept`, `_detailBeyondKept`), the instance holds kept lists, omitted totals and "taken so far" watermarks (`_warningsBeyondKeptTaken`, `_detailBeyondKeptTaken`). Two counters per kind on each side.
  3. **Progress**: `TaskSample` owns live progress; `TaskInstance` holds a frozen copy (`TakeProgress`, TaskInstance.cs:175) and `ToNodeSnapshot` uses the copy; while running, `SnapshotTaker`/`CurrentSnapshot` overlay the sample.
  4. **Checkpoint**: stored twice: `TaskInstance.Checkpoint` (loop-only; used to decide `IsCheckpointChangedBy`) and `TaskCheckpoints` (thread-safe cell for `TaskContext.Checkpoint`). Both written on a save: `TaskInstance.ChangeCheckpoint` (StepCore.cs:780) and `TaskCheckpoints.Saved` (RunLoop.cs:245). Seeded from the same journal value through `StepCore.CheckpointOf` (RunLoop.cs:76).
- "Is the task running" is checked inside `TaskInstance` 8 times (IsRunning at 155, 216, 230, 243, 259, 277, 300, 314; comment at 73 explains why no helper) and in `StepCore` at least 4 more (`FreezeSampleOf` 402, `CountsBeyondKeptChanged` 432, `LetGo` 875, `_isPending`/`MakeReady` for Pending).

### Representations of "a task's outcome" [verified]

Eight shapes across `src/`:
1. `Dagline.TaskOutcome` (internal): settle verdict only; its own doc says what the task reported "is already on the task" (TaskOutcome.cs:3-6).
2. `TaskInstance` private fields (TaskInstance.cs:31-47): the mutable master copy.
3. `NodeSnapshot` (public): Failure, BlockedBy, Message, Detail, DetailOmitted, Warnings, WarningsOmitted, StatusText, Count, Total, Waiting*, Started, Settled.
4. `TaskSettledEntry` (journal, JournalEntry.cs:84-108): Status, Detail, DetailOmitted, Warnings, WarningsOmitted, Message, Failure, BlockedBy; built 1:1 by `TaskSettledEntry.Of(NodeSnapshot)`; read back into `TaskInstance.EarlierSuccess` (TaskInstance.cs:61-71), which copies 6 of those fields by hand.
5. `Dagline.Testing.TaskOutcome` (public, TaskOutcome.cs:13-84 in Testing): projection of `NodeSnapshot` + Waited/WaitingText/Checkpoint; drops omitted counts.
6. Input payloads (Loop/Input.cs): `MessageSet` text, `DetailKept` lines, `FailureReported` (`ReportedFailure` Message + Lines, Input.cs:150), `WarningKept` text, `BodyEnded` (`TaskOutcome`).
7. `ReportedFailureException` (public): Message + Detail of one `Fail` call.
8. `CountsBeyondKept` (Loop/TaskSample.cs:186) for the omitted counts in flight.

- Name collision: two types named `TaskOutcome` with different meanings (internal "how it settled" vs Testing public "what it left behind"). GLOSSARY "Outcome" = "status, a message, detail lines and warnings": the Testing type matches it; the core type is narrower.
- Two renderers of "kept lines + N more": `PlainTextLines.Kept` (PlainTextLines.cs:269) and Spectre `Summary.Kept` (Summary.cs:227). [verified exist; not compared in depth]

### Volume limit (100 kept / omitted) [verified]

The constant is defined once: `TaskSample.Kept = 100` (Loop/TaskSample.cs:25); no other `100` literal in `src/` concerns it. It is enforced at 3 sites in 2 classes, on 2 threads:
1. `TaskSample.KeepWarning` (TaskSample.cs:88-96): task thread, decides which warnings are posted.
2. `TaskSample.KeepDetail` (TaskSample.cs:116) via `LoopTaskRun.KeptLines` (LoopTaskRun.cs:97-102): task thread, decides which detail lines (incl. those of `Fail`) are posted.
3. `TaskInstance.AddDetailLines` (TaskInstance.cs:390-397): loop thread, clamps again, and is the only clamp for the unexpected failure's type + stack trace (via `SettleWith`, 355-359), whose excess is added straight to `_detailOmitted` rather than through the sample.
Plus `TaskInstance.TakeCountsBeyondKept` (189-208) uses `Kept` as a gate (`_detail.Count >= Kept`) before folding the sample's counts in. Warnings are clamped only on the task side (`TaskInstance.Warn` appends unconditionally, 222).
- Detail lines are split by `LineBreaks.Lines` twice on the posted path: `LoopTaskRun.KeptLines` (LoopTaskRun.cs:99) and again in `TaskInstance.AddDetailLines` (392), a no-op the second time for already-split lines. For `Fail` the lines are split a third time to build the exception (TaskContext.cs:247).
- `TaskInstance.TakeCountsBeyondKept` doc (185-187) says an unexpected failure's lines "are counted here too, as the task settles"; the counting actually happens in `AddDetailLines`, not in this method. [verified; doc imprecision]

### Cancellation after a stop [verified]

Decided across 3 cooperating sites, each owning one piece, no duplication:
- Classification: `TaskOutcome.UnexpectedFailure` sets `EndedByCancellation = exception is OperationCanceledException` (TaskOutcome.cs:59); `OnceStopped()` maps it to `Cancelled` (69).
- When: `StepCore.BodyEnded` applies `OnceStopped()` only if `HasStopped` (StepCore.cs:376; `HasStopped => LifeNow is Life.Stopping`, 189), with a comment that a drain does not count.
- Precedence: `TaskInstance.Settle` lets a reported failure win over either (TaskInstance.cs:144-145); `LeaveBehind` wins over a reported failure (151).
"Cancelled never blocks": `StepCore.BodyEnded` calls `Block` only when `Status is Failed` (StepCore.cs:384-387); cascade done in `UnmetDependencies.Failed` (StepCore.cs:508).

### Catch-all around the task body [verified]

Exactly 1 site: `RunLoop.RunBodyAsync` (Loop/RunLoop.cs:322), documented as "the one place a body is invoked, and so the one catch-all" (309-310). `RunLoop.StartBody` (304) is the only caller path. The other 27 `catch` sites in `src/` are file-system filters (13, `when FileSystemFailure...`), consumer-clock guards (RunLoop 352, 382), journal close (399), loop fault (165), reporter isolation (HostedDelivery 172, PlainTextReporter 153/266, Spectre Display 45/102/108/167), and `TaskOutcome.Read` (TaskOutcome.cs:86), which guards reading the escaped exception and is subordinate to the body catch. Dagline.Testing has no catch around a body (grep of TaskHarness.cs: 0 `catch`).

### Slot/limit fitting [verified]

- The fullness rule `inUse >= size` exists once: `LimitUse.AreAllHeld` (LimitUse.cs:34), used by `Slots` (35, 104) and `LimitUse.IsFull` (31).
- "All at once or none" exists once: `Slots.Take` (Slots.cs:71-93).
- Declaration-order walk, "max running tasks reached ends the walk", "a held task is skipped and recorded": `StepCore.StartWhatFits` + `NextToTry` (StepCore.cs:572-607, 666-675).
- "Which held task can fit": `HeldTasks.First` (HeldTasks.cs:113-142) pre-checks limits with `Slots.FullLimitAmong`, then `StepCore` calls `Slots.Take`, which re-checks the same limits: each held start evaluates its limits twice. `HeldTasks` does not consider the max running tasks; StepCore's `break` on `MaxRunningTasksReached` covers it.
- After `LimitFull`, `StepCore` calls `Slots.FullLimitOf` (603), a third evaluation, to learn which limit; `Take` already knew it but returns only the enum.
- Limit sizes are held in 3 shapes: `LimitSizes` (graph-order `ImmutableArray<int>`), `StepCore._limits` (`Dictionary<string,int>` + `_maxRunningTasks`, StepCore.cs:68-70, 123-127, used only for `RunStartedEntry`, 318-319), and `Slots.LimitsIn` (`ReadOnlyDictionary<string, LimitUse>` per snapshot, Slots.cs:54-64).
- Giving back: `StepCore.GiveBackTheSlotsOf` (475-482) pairs `Slots.GiveBack` with `HeldTasks.LimitGivenBack` per limit; called from 2 sites (466, 653). The pairing is StepCore's responsibility, not enforced by either type.

### History-narrating comments [verified]

- `HeldTasks.cs:21-23`: whole paragraph describes two abandoned approaches ("Trying again every task ... made each walk try nearly all of them", "Keeping held tasks under a limit one by one ... moved a task").
- `TaskInstance.cs:73`: "a helper that took the report as a lambda cost every report a closure" (a reason, mildly historical).
- No "old engine", "used to", "no longer" (in the history sense) in the 13 files; "no longer" at TaskInstance.cs:316 and HeldTasks.cs:110,144 describes state, not history.

### Dead code / unused [verified by grep]

- `TaskOutcome.Cancelled` is reached only through `OnceStopped` (TaskOutcome.cs:69); 0 other callers in src.
- `ReportedFailureException.Detail`: 0 readers in src; read by tests (`ReportedFailureTests`). Public API, so not dead.
- `TaskInstance.WarningCount` (77): 1 caller, `StepCore.cs:971` (feeds `RollUp.TaskChanged`). `NodeSnapshot.WarningCount` computes the same sum separately for snapshot readers (RollUp.cs:64,74 read the node's), so "warning count = kept + omitted" is computed on 2 types.

### Glossary [verified]

- `TaskOutcome.LeftBehind` message "still running when the run stopped waiting" (TaskOutcome.cs:28) and TaskContext.cs:43 use "stopped waiting", which GLOSSARY lists under _Avoid_ for **Grace end**; the GLOSSARY's own **Cancelled** definition also uses it, so the glossary is self-inconsistent here.
- "let go of" (TaskContext.cs:41, TaskInstance.cs:13, StepCore `LetGo`) is not a glossary term; the glossary uses "left behind" and "grace end".

## C. State and side effects

- Runs without file system, network, real clock, threads: `TaskInstance`, `TaskOutcome`, `TaskChange`, `Slots`, `HeldTasks`, `LimitSizes`, `LimitUse`, `BlockedTasks`: yes [verified]. `TaskContext` needs a `LoopTaskRun` (concrete, needs `Inbox`, `TaskSamples`, `CurrentSnapshot`, `TaskCheckpoints`) — no seam to unit-test it alone; its tests (`TaskContextTests`, 4 tests) go through a run [inferred from usages].
- Shared mutable state in or behind the slice:
  - `WaitingScope._closed`: Interlocked (WaitingScope.cs:21).
  - `TaskSample` fields: one `Lock` per task + `Volatile` reads (TaskSample.cs:27, 140-148); written from task threads, read by loop and snapshot readers.
  - `TaskCheckpoints._texts`: `Volatile` read/write; loop writes, any thread reads.
  - `TaskInstance`, `Slots`, `HeldTasks`: loop-only, documented as not thread-safe; no enforcement.
  - `TaskOutcome` static singletons: immutable.
- Temporal coupling (not enforced by types):
  - `StepCore.FreezeSampleOf` must precede `TaskInstance.Settle`/`LeaveBehind` (StepCore.cs:374, 876), or the settle node misses the final progress/counts.
  - `HeldTasks`: `BeginWalk` -> `First` -> (`StartedFirst` only after `First` returned the task that `Take` took) -> `EndWalk`; `LimitGivenBack` between walks.
  - `Slots.FullLimitOf` valid only right after `Take` answered `LimitFull` (throws otherwise, Slots.cs:115-117).
  - `Slots.CopyTo` then `RunningTasksIn`/`LimitsIn` on the same tally.
  - `TaskInstance.ChangeCheckpoint` only after `CheckpointChangeRefusal` null and `IsCheckpointChangedBy` true and the entry written (documented at 324-328).
  - `Slots.GiveBack` must be paired with `HeldTasks.LimitGivenBack` (StepCore.cs:475-482).
- Cross-cutting: argument validation is in `TaskContext` only (structural). "Ignored once not running" is per-method in `TaskInstance` (8 copies) and per-call on the sample (`_frozen` in 5 methods of TaskSample). Error handling for bodies is structural (one catch).

## Not covered

- `StepCore` beyond the ranges listed; `SnapshotTaker`, `RollUp`, `UnmetDependencies`, `CurrentSnapshot` internals (only their calls into the slice).
- No comparison of `PlainTextLines.Kept` vs `Summary.Kept` bodies.
- Tests were counted only for a few files (TaskContextTests 4, TaskReportTests 13, SlotTryTests 2, LimitUseTests 5, ReportedFailureTests 6, FailureTests 10, WaitingTests 10, WaitUntilAsyncTests 12, HeldTaskOrderTests 3, LimitTests 6, BlockingTests 11); no direct unit tests construct `TaskInstance`, `Slots` or `HeldTasks` (grep `new TaskInstance|new Slots|new HeldTasks` in tests: 0; `SlotTryTests` and `StepCoreEffectTests` use `TaskOutcome.*`).
- ADR texts were taken from the task brief, not re-read.
