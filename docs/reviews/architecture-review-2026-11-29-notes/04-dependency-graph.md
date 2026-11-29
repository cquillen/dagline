# 04 Dependency graph of the production code (step 4)

Question: what is the real dependency graph of `src/`, and where does it run against the intended direction?

## How I searched

- A throwaway script and its outputs (not kept). It reads all 113 `.cs` files under `src/Dagline` (incl. `Loop/`), strips `//`, `///`, `/* */` comments and string
  literals, collects the 156 declared type names (class/struct/record/interface/enum/delegate, nested and secondary types included), then for each file
  records every *other file's* declared type it names. Tokens after a `.` (member access) and tokens in a member-declaration position (`int Run {`) are
  dropped to cut member-name collisions. Files are assigned to slices S1-S6 by the orchestrator's list (0 files unassigned).
- Edge unit in the matrix: one **distinct (source file, referenced type) pair** whose files lie in different slices.
- Residual false positives I checked by hand and removed from the matrix below (they remain in `out2.txt`): `RunEvent->Node` and `SnapshotChange->Node`
  (property named `Node`, type `NodeSnapshot`), `Snapshot->Journal` (property named `Journal`, type `JournalInfo`, Snapshot.cs:54,117), `JournalInfo->Run`
  (property `int Run`, JournalInfo.cs:30). An earlier un-filtered pass also produced `Inbox->RunLoop` (it is `host.RunLoop(continuation)`, Inbox.cs:100) and
  `IRunHost->RunLoop` (method name, IRunHost.cs:30); both are gone from the filtered pass. **[verified]**
- Grep for I/O, JSON, threading, clock and console (patterns quoted in section 4) over all three projects, comment lines excluded, every hit reviewed.
- Composition: grep for `new X(` of every loop/engine type and for `JournalFile.Create/Open`, `Run.Start`, `ThreadPoolHost.Instance`.
- Public surface: type names parsed from `src/Dagline/PublicAPI.Shipped.txt` + `Unshipped.txt` (64 public types incl. nested event types).
- Spectre/Testing: for each public Dagline type, `grep -w` file count and non-comment occurrence count.
- The text-level method cannot see `using static` imports or `var`-inferred types; it may under-count edges that only flow through inference. **[inferred]**

## 1. Slice-to-slice edge matrix (rows = from, cols = to)

| from \ to | S1 Graph | S2 Loop/lifecycle | S3 Task/scheduling | S4 Snapshot/events | S5 Journal | S6 Text |
|---|---|---|---|---|---|---|
| **S1** Graph | - | 0 | 1 | 0 | 0 | 1 |
| **S2** Loop/lifecycle | 29 | - | 10 | 38 | 20 | 2 |
| **S3** Task/scheduling | 16 | 7 | - | 11 | 1 | 2 |
| **S4** Snapshot/events | 11 | 13 | 6 | - | 2 | 0 |
| **S5** Journal | 8 | 3 | 1 | 6 | - | 2 |
| **S6** Plain text | 4 | 3 | 2 | 23 | 1 | - |

Every slice except S1 reaches every other slice, or all but one. Slice-level graph: S1->{S3,S6}; S2->all; S3->all; S4->{S1,S2,S3,S5};
S5->all; S6->all. **[verified, script]** The full pair lists were in the script output (not kept); the ones that matter are quoted below.

## 2. Cycles

### Slice level
Every pair among S2..S6 is mutually reachable; S1 joins the cycle only via `TaskBody -> TaskContext` (S1->S3). **[verified, script]**

### File/type level (strongly connected components, false positives removed)
- **One 40-file SCC** spanning S1, S2, S3, S4, S5: BlockedTasks, BuiltNode, CheckpointSave, ChildNodes, CurrentSnapshot, DeclaredDependency, Dependency,
  DependencyCycles, Graph, GraphBuilder, GraphValidation, GroupNode, IReporter, ISnapshotSource, Inbox, Input, Journal, JournalEntry, JournalFile, JournalFold,
  JournalJson, LimitSizes, LoopTaskRun, Node, NodeSnapshot, RunEvent, RunOptions, Slots, Snapshot, SnapshotChange, SnapshotTaker, TaskBody, TaskChange,
  TaskCheckpoints, TaskContext, TaskDependencies, TaskInstance, TaskNode, TaskSamples, WaitingScope. **[verified, script]**
- `StepCore`, `RunLoop`, `Run`, `Runner`, `HostedDelivery`, `Effect`, `Continuation`, `RunSettings` are **not** in it: nothing in the core points back at
  them (`Graph -> StepCore`: no path). The top of the stack points the right way. **[verified, script]**
- **The hinge is `TaskBody -> TaskContext -> LoopTaskRun`.** `TaskBody` is `public delegate Task TaskBody(TaskContext context)` (TaskBody.cs:29); a
  `BuiltTask` holds the body (BuiltNode.cs:43); `TaskContext` is a concrete sealed class holding the loop's port `LoopTaskRun _run` (TaskContext.cs:60,63);
  `LoopTaskRun(Inbox, TaskSamples, Graph, CurrentSnapshot, TaskCheckpoints)` (Loop/LoopTaskRun.cs:19). Path from the graph to the journal file:
  Graph -> BuiltNode -> TaskBody -> TaskContext -> LoopTaskRun -> CurrentSnapshot -> Snapshot -> SnapshotTaker.cs -> Slots -> LimitSizes -> RunOptions ->
  Journal -> JournalFile. Cutting only `TaskBody -> TaskContext` splits the 40-file SCC into: the S1 graph SCC (10 files, internal to S1, see below), plus
  one 10-file SCC {IReporter, ISnapshotSource, LimitSizes, RunEvent, RunOptions, Slots, Snapshot, SnapshotTaker, TaskChange, TaskInstance}. **[verified, script]**
- The remaining 10-file read-model SCC closes through two loops:
  - `TaskInstance -> RunEvent` (builds TaskStatusChanged etc.) `-> ISnapshotSource` (`RunStarted.Source`, RunEvent.cs:47,54) `-> Snapshot ->
    SnapshotTaker.cs -> TaskInstance` (`Record(int, TaskInstance)`, SnapshotTaker.cs:72). **[verified]**
  - `RunOptions -> IReporter -> Snapshot -> SnapshotTaker.cs -> Slots -> LimitSizes -> RunOptions` (`LimitSizes.For(Graph, RunOptions)`, LimitSizes.cs:27,50).
    **[verified]**
  - `Snapshot -> SnapshotTaker.cs` is a **file-placement artifact**: Snapshot names `SnapshotJournal`, which is declared at the end of SnapshotTaker.cs
    (SnapshotTaker.cs:249). At type level Snapshot does not use SnapshotTaker. **[verified]**
- Within S1: {BuiltNode, Dependency} and a 10-file SCC {ChildNodes, DeclaredDependency, DependencyCycles, Graph, GraphBuilder, GraphValidation, GroupNode,
  Node, TaskDependencies, TaskNode}: the public node builders (GroupNode/TaskNode) and GraphBuilder refer to each other (9 mutual file pairs). This is the
  builder API, not a layering inversion. **[verified, script; judgement inferred]**
- Within S5: {JournalListing, Journals} and {JournalLocation, JournalNotFoundException} (2-cycles). **[verified, script]**
- Other notable mutual type pairs: `Input <-> TaskOutcome` in the unfiltered pass (TaskOutcome.cs uses NodeStatus/FailureKind, Input.cs:108,130 carries
  TaskOutcome; the back edge was the `ReportedFailure` member-name collision, gone when filtered). **[verified]**

## 3. Edges running against the intended direction

Intended: Graph <- rules <- step core <- loop; journal and reporters outer; snapshot/events a read model on graph + rules only.

### 3a. Graph model -> runtime (1 edge, the main one)
- `TaskBody -> TaskContext` (S1->S3), and through the concrete TaskContext into the loop (`LoopTaskRun`, S2). The graph model cannot be compiled or
  reasoned about without the loop's task port. **[verified]**
- `GraphException -> ProblemsText` (S1->S6, GraphException.cs:23): a shared text helper; harmless direction-wise. **[verified]**

### 3b. Read model (S4) -> engine internals
- `NodeSnapshot -> ProgressSample` (NodeSnapshot.cs:285,289: `internal WithProgress(in ProgressSample)`, `HasProgress`). `ProgressSample` is declared in
  Loop/TaskSample.cs:183, next to the lock/Volatile-guarded `TaskSample`. The public read model depends on a loop file. **[verified]**
- `SnapshotTaker -> TaskInstance` (engine-mutable per-task state; SnapshotTaker.cs:72), `-> Slots` (mutable slot accounting; :33), `-> TaskSamples`
  (thread-shared samples; :35), `-> ChunkedList`. SnapshotTaker is internal and is effectively part of the step core, though sliced under S4. **[verified]**
- `Snapshot -> ChunkedList` (Snapshot.cs:20; internal persistent list in S2), `-> BlockedTasks`, `-> LimitUse` (public values from S3). **[verified]**
- `Snapshot/SnapshotChange/RunEvent -> DrainState, StopState, StopRequester, RunOutcome`: these are public value types whose files sit in the S2 slice; they
  are read-model vocabulary, so this is a slice-placement issue, not a real inversion. **[verified edges; judgement inferred]**
- `Snapshot -> JournalInfo`, `SnapshotTaker -> JournalInfo` (S4->S5, public value) and the internal `SnapshotJournal` record (SnapshotTaker.cs:249). **[verified]**
- `RunEvent.RunStarted` carries `ISnapshotSource` (RunEvent.cs:47,54): the event (read model) carries a live handle to the run's current snapshot. By design
  (ADR 0010 reporters pull snapshots) but it is the edge that ties events to the loop's `CurrentSnapshot`. **[verified]**

### 3c. Journal (S5) -> read model / lifecycle
- `JournalEntry -> NodeSnapshot` (`TaskSettledEntry.Of(NodeSnapshot, DateTimeOffset)`, JournalEntry.cs:97): the persisted format is built from the public
  read model. **[verified]**
- `JournalWriteException -> Snapshot` (JournalWriteException.cs:26-37): a public journal exception carries a full run snapshot. **[verified]**
- `JournalEntry/JournalFold/JournalSummary -> RunOutcome` (public enum in the S2 slice). **[verified]**
- `JournalFold -> TaskCounts`, `JournalSummary -> TaskCounts`, `-> NodeStatus` (read-model types). **[verified]**

### 3d. Task side (S3) -> loop
- `TaskContext -> LoopTaskRun` (TaskContext.cs:60,63), `WaitingScope -> LoopTaskRun` (WaitingScope.cs:9,13). **[verified]**
- `TaskInstance -> TaskSample, CountsBeyondKept, ProgressSample, CheckpointSave` (TaskInstance.cs:189-200; Loop/ types). `TaskInstance` (step-core state)
  depends on the thread-shared sample types of the loop. **[verified]**
- `TaskInstance -> TaskSettledEntry` (TaskInstance.cs:61, `EarlierSuccess(BuiltTask, TaskSettledEntry)`): the task instance is built from a journal record type.
  **[verified]**
- `LimitSizes -> RunOptions` (LimitSizes.cs:27,50): a scheduling rule reads the public options type, which in turn holds `Journal` and `IReporter`s
  (RunOptions.cs:105). **[verified]**

### 3e. Step core purity (ADR 0015: "no thread, no clock and no await", StepCore.cs:9)
- No `TimeProvider`, no `Task`/`await`, no `System.IO`, no lock/Interlocked/Volatile in Loop/StepCore.cs (grep; the only `.Path.` hits are NodePath
  members). **[verified]**
- Ambient reads: `Environment.UserName`, `Environment.MachineName` (StepCore.cs:71-72), used in the run-started journal entry (:316-317). **[verified]**
- The core reads thread-shared mutable state directly: `TaskSamples Samples` (StepCore.cs:133,162), `Samples[task].Freeze()` and `TakeCountsBeyondKept()`
  (:405-407, :419). `TaskSample` is written from task threads under a `Lock` and `Volatile` (Loop/TaskSample.cs:27-177). So a step's result depends on
  what task threads wrote, not only on the input it was given. **[verified]**
- The core builds journal entry records (S5 data types: `RunStartedEntry`, `TaskStartedEntry`, `SetAsideEntry`, `Checkpoint*Entry`, `TaskSettledEntry`,
  `RunEndedEntry`) and `JournalFlush` effects; the I/O itself stays in RunLoop/JournalFile. Direction: core -> journal *format*. **[verified]**
- The core takes `ISnapshotSource` only to place it in `RunStarted` (StepCore.cs:117,338). **[verified]**

### 3f. Plain-text reporter (S6)
- Uses only public read-model types plus internal text helpers and `GracePeriodRules.IsUnlimited` (PlainTextLines.cs:135). Direction is correct
  (outer -> read model). **[verified]**

## 4. Where I/O, JSON, threading, clock and console appear (comment lines excluded)

Patterns: IO `System\.IO|File\.|Directory\.|FileStream|Path\.|IOException` (NodePath `.Path.` hits removed by hand); JSON
`System\.Text\.Json|Utf8JsonWriter|JsonSerializer|JsonDocument|JsonElement`; threading `lock(|Lock|Interlocked|Volatile|Monitor.|Task.Run|ThreadPool|
SemaphoreSlim|ConcurrentQueue|ConcurrentDictionary|TaskCompletionSource|UnsafeQueue`; clock `TimeProvider`; console `\bConsole\b`.

| Concern | src/Dagline | src/Dagline.Spectre | src/Dagline.Testing |
|---|---|---|---|
| System.IO (real) | DirectoryEntries, FileSystemFailure, Journal, JournalFile, JournalLocation, JournalLock, Journals, WatchedFileStream (8, all S5) | none (hits were `.Path.`) | TaskHarness (temp dir create/delete, :199-201, :320) |
| System.Text.Json | JournalEntry (attributes only, :1, :25-33), JournalFile, JournalJson (3, all S5) | none | none |
| Threading primitives | ConsoleStop (Lock), Loop/CheckpointSave (TCS), Loop/HostedDelivery (Lock, Interlocked), Loop/Inbox (ConcurrentQueue, Interlocked), Loop/RunLoop (TCS), Loop/TaskCheckpoints (Volatile), Loop/TaskSample (Lock, Volatile), Loop/ThreadPoolHost (Task.Run), OnThePool (ThreadPool.UnsafeQueueUserWorkItem), PlainTextReporter (Lock), Runner (ThreadPoolHost.Instance), WaitingScope (Interlocked) - 12 files | Display | Doorbell, InstantClock, ManualHost, ScriptedClock, ScriptedRun |
| TimeProvider | Journal, JournalFile, Loop/RunLoop, PlainTextReporter, Run, RunOptions (`TimeProvider.System` default, :72), RunSettings, TaskContext - 8 files | AutoReporter (`?? TimeProvider.System`, :12), Display, SpectreOptions | InstantClock, RealTimeLimit (uses `TimeProvider.System` directly, :15,32,54), ScriptedClock, ScriptedRun (:98), TaskHarness |
| Console | ConsoleStop only (`Console.CancelKeyPress`, :82,105) | 10 files (Spectre.Console) | none |
| Other ambient | StepCore `Environment.UserName/MachineName` (:71-72); JournalId `RandomNumberGenerator` (:25); ProblemsText `Environment.NewLine` (:10); PlainTextReporter `TimeProvider.System` fallback (:130) | | |

All in one namespace `Dagline` (no sub-namespaces, `Loop/` folder included). **[verified]** Within S1 (graph) and S4 (snapshot), no I/O, JSON, clock,
or threading primitives. `Task` appears in S1 only as the `TaskBody` return type and in builder signatures. **[verified, grep]** `ConsoleStop` (the one
console use in the core) is in `src/Dagline` and touches `System.Console`; AGENTS.md bans UI/console *libraries*, and a `BannedSymbols.Console.txt` sits in
the project. **[verified file exists; whether it bans `CancelKeyPress` not checked]**

## 5. Composition: where a run's object graph is built

One root, `Run.Start(Graph, RunOptions, IRunHost, CancellationToken)` (Run.cs:113-125):
`RunSettings.From(graph, options)` (:122, which calls `LimitSizes.For`, RunSettings.cs:39) -> `options.Journal.Open(settings.TimeProvider)` (:123, opens the
`JournalFile` via `Journal.Open` -> `JournalFile.Create/Open`, Journal.cs:161,167,173) -> `new Run(new RunLoop(graph, settings, reporters, journal, host))` (:125).
`RunLoop`'s constructor then builds the rest (Loop/RunLoop.cs:70-77): `Inbox`, `HostedDelivery`, `TaskSamples`, `CurrentSnapshot`, `StepCore`,
`TaskCheckpoints`, `LoopTaskRun`; and per task `new TaskContext(...)` (:304). `StepCore`'s constructor builds the core's own parts (StepCore.cs:122-155):
`Continuation`, `Slots`, `HeldTasks`, `UnmetDependencies`, `TaskInstance`s, `RollUp`, `SnapshotTaker`. **[verified]**

Entry points into that root: `Runner.Start/RunAsync` (Runner.cs:143-144, passes `ThreadPoolHost.Instance`) and `ScriptedRun` (Dagline.Testing/ScriptedRun.cs:111,
passes `ManualHost`). `ConsoleStop.Hook(run)` (ConsoleStop.cs:76-80) is a separate, consumer-invoked attachment, outside the root. Reporters are constructed by
the consumer (`PlainTextReporter` also inside Spectre's AutoReporter.cs:33 and Display.cs:128). So: one composition root, split across three constructors
(Run.Start -> RunLoop ctor -> StepCore ctor); the journal file is opened in `Run.Start` *before* the loop exists and is passed in as a concrete `JournalFile`
(no seam). `StepCore` takes an optional `TaskSamples? samples = null` and makes its own when none is given (StepCore.cs:117,133) - a second construction path,
presumably for tests. **[verified; "for tests" inferred]**

## 6. Public vs internal

- The compiler forbids internal types in public signatures, so none appear there. What appears instead is public types whose *internal* members carry
  internal engine types (counts from a throwaway script, 54 public type files):
  - `TaskContext` (public) -> `LoopTaskRun`, `WaitingScope`, `BuiltTask`, `Arguments`, `LineBreaks`: a public facade over the loop's internal port. **[verified]**
  - `NodeSnapshot` -> `BuiltNode`, `BuiltGroup` (internal ctor, NodeSnapshot.cs:6) and `ProgressSample` (:285-289); 17 public properties with `internal init`
    (NodeSnapshot.cs:85-269), plus an internal-only `WarningsBeneath` (:192). **[verified]**
  - `Snapshot` -> `ChunkedList`, `SnapshotJournal`; internal ctor (Snapshot.cs:30) and `internal WithNodes` (:290). **[verified]**
  - `Graph` -> `BuiltGroup`, `BuiltNode`, `BuiltTask`, `DeclaredDependency`, `LimitName`, `TaskDependencies`: the public Graph is the carrier of the internal
    built model the engine runs on. **[verified]**
  - `Journal` -> `JournalFile`, `JournalLocation`, `WatchedFileStream`, with 4 internal subclasses in the same file (NoJournal, NewJournal, ContinuedJournal,
    WatchedFileJournal) and `internal JournalFile? Open(TimeProvider)` (Journal.cs:122-173): public options value that is also the file factory. **[verified]**
  - `Journals` -> `FileSystemFailure`, `JournalFile`, `JournalId`, `JournalLocation`, `JournalLock`. `JournalSummary` -> `JournalFold`. **[verified]**
  - `Run` -> `RunLoop`, `RunSettings`; `Runner` -> `ThreadPoolHost`. **[verified]**
  - `RunEvent` subclasses have internal ctors (e.g. RunEvent.cs:284, 342); `JournalWriteException` internal ctor takes a Snapshot (:26). **[verified]**
- `IRunHost` is public and lives in `Loop/` (the ADR 0015 seam for the scripted run). It references no internal type. **[verified]**

## 7. Dagline.Spectre and Dagline.Testing

Public Dagline types used (grep -w, files / non-comment occurrences):
- **Spectre: 23 of 64** public types. Top: NodeStatus 9/44, Snapshot 12/33, NodeSnapshot 7/24, Journal 3/6, RunStarted 4/5, RunEnded 3/5, RunOutcome 1/5,
  IReporter 3/5, WarningAdded 2/4, RunEvent 3/4, PlainTextReporter 3/3, NodePath 2/3; the rest 1 each (TaskCounts, StopState, StopRequester, JournalInfo,
  FailureKind, BlockedTasks, RunResult, RunOptions, ISnapshotSource, ConsoleStop - the last four in docs only). It reads only the read model + IReporter.
  **[verified]**
- **Testing: 21 of 64.** Top: Run 3/18, Snapshot 2/4, Journal 1/4, TaskBody 1/3, RunOptions 3/3, RunResult 2/2, NodeStatus 2/2, NodePath, JournalDurability,
  Graph, plus IRunHost (ManualHost implements it, ManualHost.cs:26), GraphBuilder, TaskContext, RunEvent, WaitingChanged, NodeSnapshot. **[verified]**

Re-implementations of core logic:
- `DisplayText.OneLine` (Spectre DisplayText.cs:36) is a self-declared copy of core `LineBreaks.OneLine` (LineBreaks.cs:10); its doc says "It is a copy of
  the core's internal LineBreaks.OneLine: the package boundary keeps that rule internal" (:32). **[verified]**
- Duration text: core `DurationText.Of` (DurationText.cs:15: `3.1s`, `1m15s`, `2h14m`, tenths) and Spectre `DisplayText.Duration` (DisplayText.cs:45-59:
  `45s`, `20m 44s`, `1h 15m`, whole seconds). Same structure (clamp negative, < 1 min, < 1 h, hours never folded into days), different format. Two homes of
  "how a duration is written". **[verified]**
- Counts per status: core `CountsText.PerStatus` (CountsText.cs:25-36, lifecycle enum order, status words from `NameText.Of`, `(N earlier)` suffix) vs Spectre
  `Tally` (Tally.cs:46-58: its own order succeeded, working, waiting, ready, pending, failed, blocked, cancelled, warnings; status words hard-coded as string
  literals; same `(N earlier)` suffix :40). Pluralised count helper exists twice: `CountsText.Of` (:17) and `DisplayText.Count` (:22, with N0 grouping). **[verified]**
- Status words: core derives them from the enum (`NameText.Of`); Spectre hard-codes "succeeded"/"failed"/... in Tally.cs:50-57 and ProblemsPane.cs:67-68. **[verified]**
- Run outcome headline: Spectre `Summary.cs:32-37` switches on `RunOutcome` for "Run complete/incomplete/stopped/unrecorded"; core PlainTextLines has its own
  outcome wording (:118). Different text per reporter; whether the rule (which outcome is "bad") is duplicated was not examined. **[inferred]**
- Roll-up / status ordering / journal paths: not re-implemented in either package; Spectre reads `snapshot.Counts.Working/Waiting/Unsucceeded`, `IsWaiting`,
  `Failed`, `Cancelled` from the core. Spectre falls back to the core's `PlainTextReporter` rather than reproducing it. **[verified for the greps run]**
- Testing: `Dagline.Testing.TaskOutcome` (public record) copies NodeSnapshot fields one by one (TaskOutcome.cs:15-26); same name as the internal core
  `Dagline.TaskOutcome` (a different concept). `RealTimeLimit` uses `TimeProvider.System` directly. `TaskHarness` manages its own temp journal directory.
  **[verified]**

## Not covered

- Tests, samples, benchmarks (out of scope).
- Method-level call graph (only type references); `var`-inferred and `using static` dependencies.
- Whether `BannedSymbols.Console.txt` covers `Console.CancelKeyPress`; whether duplicated outcome wording encodes a duplicated rule.
- Line counts per edge (the matrix counts distinct file->type pairs, not occurrences; occurrence counts were in the script output `fedges`, not printed).
