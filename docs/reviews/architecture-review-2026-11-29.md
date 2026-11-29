# Dagline architecture review, 2026-11-29

Reviewed: `main` at e400198 (after the engine rebuild, #139 / PR #159), whole repository, no focus area. Read-only: no source file was changed.
Working notes for every claim below are in [`architecture-review-2026-11-29-notes/`](architecture-review-2026-11-29-notes/). A parenthetical such as "(08b)" or "(04-s2)" names the notes file that starts with it. The notes are a working record: where they and this report differ, this report is the later word.

## 1. Summary

The system is close to a coherent whole. Yesterday's engine rebuild left the hard parts in good shape: one loop owns a run; there is one composition
root (`Run.Start`), one journal fold shared by continue and listing, one snapshot builder, one catch-all around a task body, one site that decides the
run outcome (`StepCore.EndIfDone`), and the display keeps frame building apart from the terminal. The step core has no thread, clock or await. What is
left is the residue of building one capability at a time. Five conclusions:

1. **A task's outcome has no single owner** (finding F1, highest ongoing cost). It is held in 7 shapes, and its fields are copied one hop at a time. The
   100-kept rule is enforced at 3 sites on 2 threads, and the checkpoint lives in two cells, the second written by the loop. Adding one new kept report
   would edit about 12 production files, and about 13 of its roughly 16 edits would repeat one another.
2. **The two reporters each re-decide what the summary says** (F2). They agree on wording rules but select content twice, differ in 4 places from the
   v0.1 rule "same content as plain text", and each infers on its own that `StopRequester.Dagline` means the journal failed.
3. **The test suite is strong but has no shared approach, and it breaks two of its own rules** (T1, T2). 590 of the 655 tests are intent tests and
   none is worthless. But 201 test journals flush to disk where the standard prescribes `QuickJournal` (15 uses). About 29 order-dependent tests still
   run on the thread pool instead of a scripted run. There are at least 7 ways to drive a run and 14 private reporters. This matches the known
   causes of flaky Windows CI.
4. **The journal's on-disk names are defined implicitly**, by C# record parameter names and public enum member names (F6). Only one 9-line
   fixture, holding 6 of the 8 entry kinds, guards the promise that every later release reads earlier journals. Changes are rare, but this is
   persisted data, so it is the highest-risk gap.
5. **The read model reaches into engine internals** (F4). `SnapshotTaker` reads `TaskInstance`, `Slots` and the loop's sample types, and `RollUp`
   is driven by public event types. Those edges close a 10-file cycle inside the read model; the larger 40-file cycle hinges on `TaskBody` → the concrete `TaskContext`.

**Fix first:** a suspected unreleased journal-format bug. Every run end on `main` most likely writes an extra `isOneARunRecords` field (section 13). It has to be fixed on its own, before the next release and before the first work item. The **Implementation plan** below orders all the work.

**Overall judgement:** the system is about one focused round from coherent, not a redesign. Every finding has an incremental fix inside the current
architecture. There is one optional breaking change, and no change to persisted data. The order is the test track first (9 items, T-7 in two parts), then the code
track (9 items).

## Implementation plan

The work is 27 one-session items in 9 rounds (waves 0a and 0b, then waves 1 to 8). Each item merges to `main` on its own with the build green, and at most four items run at once.

The items:
- the 18 work items in sections 8 and 9 (T-7 counts as two);
- six bug fixes: B-0 and the five that the decisions in section 13 created;
- two docs items: D-1 at the start and D-2 at the end.

The order follows four rules:
- Behaviour fixes land first, so the test track characterizes final behaviour, not behaviour about to change.
- The test track lands before the code track, so every code item is protected by the consolidated suite.
- A test item and the code it tests never change together. A bug fix is its own item, with its test and a CHANGELOG line, and is never folded into a refactor.
- An item that touches many shared files runs alone, so parallel branches do not conflict.

### Bug fixes and docs items

| Item | What | Files | Decision |
|---|---|---|---|
| B-0 | `RunEndedEntry.IsOneARunRecords` is no longer written to the journal (`[JsonIgnore]` or a method). Unreleased, so no released journal holds the field | `src/Dagline/JournalEntry.cs` | section 13, suspected bugs |
| B-1 | The plain-text summary lists the tasks not reached (`Snapshot.NeverReached`), as the display does | `src/Dagline/PlainTextLines.cs` | 1 |
| B-2 | The display summary shows a cancelled task's last progress, as plain text does | `src/Dagline.Spectre/Summary.cs` | 1 |
| B-3 | `ConsoleStop` escalates one step from where the run is: a press drains a run with no drain applied and stops a drained one; SIGTERM always stops. Adds the ADR 0014 sentence | `src/Dagline/ConsoleStop.cs`, ADR 0014, docs | 2 |
| B-4 | `InstantClock` moves each timer to its due time, never backwards, so concurrent delays no longer add up | `src/Dagline.Testing/InstantClock.cs` | 3 |
| B-5 | The display header hides "N ready, held" once a drain or a stop is applied | `src/Dagline.Spectre/Header.cs` | 4 |
| D-1 | Glossary additions (section 11); the `DaglineException` doc (decision 5); stale text: the Batch sample README (`:36`, `:69`), the Basic sample's exit-code comment, the `RunConfigurationException`/`Runner.Start` docs, the AGENTS.md "scripted driver" line; update the #69 and #79 checklists | docs and XML docs only | 5 |
| D-2 | AGENTS.md conventions section; CODING_STANDARDS updates; ADR 0017; ADR 0015 and ADR 0010 amendments (decision 6) | docs only | 6 |

The four remaining suspected bugs are the display's alternate screen, the harness's planted checkpoint, the undisposed token sources and the reader's asymmetry. Each is filed and fixed on its own at any point, preferably in wave 0b or later, and never inside a refactor.

### Waves

| Wave | Items (run in parallel) | Waits on | Why this order |
|---|---|---|---|
| 0a | B-0 · B-1 · B-3 · B-4 | nothing | Small, independent behaviour fixes in different files of core and the testing package. B-0 must land before any fixture is written |
| 0b | B-2 · B-5 · D-1 | nothing (D-1 after 0a if it names B-3's rule) | The two display fixes are in different files; D-1 gives every later item its vocabulary |
| 1 | T-1 journal fixtures · T-2 flush before dependents · T-4 script limit/stop tests · T-5 script live journal/reporter runs | B-0 (T-1); wave 0 merged | Characterization and rebinding first; the four touch different test files |
| 2 | T-3 QuickJournal everywhere (alone: about 50 test files) · C-1 journal names pinned | T-1, T-2 | T-3 is mechanical but wide. C-1 is the one code item allowed early: T-1 protects it, and it touches only `src/` journal files |
| 3 | T-6 one set of test helpers (alone) | T-3, T-4, T-5 | Moves helpers every later test item uses |
| 4 | T-7a Dagline.Tests rebinds and removals · T-7b Spectre and Testing · T-8 display and testing-package gaps | T-6 | Different test projects. The test track ends here |
| 5 | C-2 kept lines · C-7 grace period with its effect · C-8 pure step core and residue | test track done | Independent code items in different files |
| 6 | C-3 outcome owned by the task record (alone; benchmarks before and after) | C-2 | The widest code change, and the only one that adapts `StepCoreEffectTests` mechanically |
| 7 | C-4 one home for a checkpoint · C-5 stop reason and summary answers | C-3; C-5 also T-8 | C-4 edits `TaskInstance` after C-3; C-5 is in the reporters |
| 8 | C-6 read model off engine internals (benchmarks) · then C-9 (optional) · D-2 | C-3, C-4 | C-6 needs the new `Outcome`; D-2 describes the finished structure, so it lands last |

### Gates for every item
- `dotnet build` and `dotnet test` pass on the item's branch, and CI is green on all three operating systems.
- A test item changes only `tests/` and `samples/*.Tests`. A code item changes only `src/` and `docs/`, apart from the mechanical test adaptations its issue lists. A bug fix adds the test that shows the bug.
- Public API or behaviour changes go into `PublicAPI.Unshipped.txt`, `CHANGELOG.md` and `docs/` in the same PR (B-1 to B-5, C-5, C-9).
- C-3 and C-6 also run the benchmarks before and after, with no regression in time or allocation, the gate the engine cutover used.
- T-1's fixtures are generated once, checked in, and never regenerated.

### How to run it
1. **Make the issues** with your own to-spec and to-ticket runs, as for #139: one spec covering this plan, and one sub-issue per item whose blocking edges match the "Waits on" column. The item texts in sections 8 and 9, and the rows above, are written to be filed unchanged.
2. **One item per session, one branch and PR per item**, each in its own git worktree, since parallel sessions share the main checkout. Start a wave once the previous wave's items have merged.
3. **Review each PR before merging** against the item's "Tests that prove intent is preserved" list.

**Cost:** 27 sessions in 9 rounds.

## 2. Capabilities and test assessment

### Capabilities (step 1)
Full tables: `01a-capabilities-v01.md` (about 85 capabilities in 15 areas, issues #3–#79) and `01b-capabilities-later-and-surface.md` (#81–#160,
public surface). Every v0.1 public member and docs clause has a trace today, renamed or changed. Intent changed in four places only: ending a run early
(a drain was added and the token became the stop, ADR 0014/0016), a failed journal write (now the Unrecorded outcome, exit code 3), the reporter wait
(now a timed option), and the harness's stop-at-wait clock.

| Area | Capabilities (intent) | Specified by | Entry point |
|---|---|---|---|
| Graph | Handles, consumer-chosen segments, paths as identity, titles, one build reporting every problem, single-use builder, immutable reusable graph, declaration order | #6, #14, #37 | `GraphBuilder`, `TaskNode`/`GroupNode`, `NodePath`, `GraphException` |
| Dependencies | Requires/after, group = whatever is beneath, gates on collections, requires wins, blocked cascade at once, after never blocks, cancelled never blocks, `StatusOf` | #6, #7, #37, #46 | `Requires`/`After`, `TaskContext.StatusOf` |
| Status and roll-up | Seven forward-only statuses, group roll-up, run outcome complete/incomplete/stopped/unrecorded, exit codes 0–3 | #7, #37, #139 | `NodeStatus`, `RunOutcome.ToExitCode` |
| Task reports | Progress (sampled), warnings, message, detail, reported vs unexpected failure, 100 kept, thread-safe context | #37, #103, #139 | `TaskContext` |
| Limits | Named limits on tasks and groups, sizes and max running tasks in options, declaration-order starts, all slots or none | #8, #37, #82 | `RunOptions.Limits/MaxRunningTasks` |
| Ending early | Drain, stop (token or `Run.Stop`), grace period, grace end and letting go, Ctrl+C/SIGTERM hook | #46, #92, #108, #139 | `Run.Drain/Stop`, `ConsoleStop.Hook` |
| Waiting | Waiting marker, wait helper on the run's clock | #9, #46 | `BeginWaiting`, `WaitUntilAsync` |
| Reporters | One event order, snapshot with every event, live source, drop on throw, reporter wait, plain-text reporter | #11, #37, #44, #45, #154 | `IReporter`, `RunEvent`, `Snapshot`, `PlainTextReporter` |
| Journals | New/continue/none, generated id, listing, delete, lock, durability choice, killed process, failed write, set-asides, graph differing from journal | #10, #53–#59, #110, #141, #151 | `Journal`, `Journals`, `RunOptions.Journal` |
| Checkpoints | Opaque text up to 4 KB, durable before save returns, kept until success | #9, #55 | `SaveCheckpointAsync`, `Checkpoint` |
| Subsets | A smaller graph the app builds | #12, ADR 0011 | (docs only) |
| Display | Auto choice, own frames on the alternate screen, panes, stop banner, summary, small terminals, fallback to plain text | #13, #60–#68 | `SpectreReporter.Create`, `SpectreOptions` |
| Testing package | Task harness, instant clock, scripted run on the host seam | #27, #70–#73, #155 | `TaskHarness`, `InstantClock`, `ScriptedRun`, `IRunHost` |
| Acceptance sample | 1,500-task sample with fakes and four harness tests | #74–#79 | `samples/` |

Behaviour that no issue asked for (01b): PR #131 added `LimitUse.IsFull`, `Snapshot.WithWarningsInThisRun` and `EarlierSuccessesWithWarnings`. PR #133
starts the grace period before `StopRequested` is published. PR #128 leaves out a journal whose directory is deleted mid-listing. Every v0.1 issue
has an implementation. The two hand-check issues (#69, #79) are open, have no comments, and their checklists describe the Ctrl+C behaviour from
before ADR 0014.

### Test classification (step 2)
Counted by `[Test]` method; a parameterised method counts once. Total 655: `Dagline.Tests` 498, `Dagline.Spectre.Tests` 67, `Dagline.Testing.Tests`
86, sample tests 4.

| Project | Intent | Structure-coupled | Duplicates | No-value | Other |
|---|---|---|---|---|---|
| Dagline.Tests (engine half and journal/reporter half) | about 450 | 23 | 25 | 0 | — |
| Dagline.Spectre.Tests | 57 | 5 | 1 | 0 | 4 test the screen emulator itself |
| Dagline.Testing.Tests | 78 | 2 | 6 | 0 | — |
| Samples.Batch.Tests | 4 | 0 | 0 | 0 | — |
| **Total** | **about 590** | **30** | **32** | **0** | 4 |

(The two `Dagline.Tests` readers both counted `ConsoleStopTests`, so their summed 508 is 10 over the grep count of 498. The intent figure for that
project is adjusted to match.)

`StepCoreEffectTests` (13) and `SlotTryTests` (2) are counted as structure-coupled because they drive the internal step core. Every one of them pins
an order or a cost that ADR 0015 or CODING_STANDARDS sanctions, and 7 of the effect tests have no whole-run equivalent. They stay.

Suite architecture:
- **Organisation.** Drain, stop, grace-period, limit and validation tests are each spread over 3–7 files. `SchedulingTests` uses a word that the
  glossary lists under _Avoid_.
- **Levels.** In the engine half, 48 tests are scripted, 105 run on the pool and 73 do no run. About 29 order-dependent tests run on the pool, against
  the standard (15 limit, max-running-tasks and stop tests, plus 14 live journal and reporter runs).
- **Setup.** There are at least 7 ways to drive a run, at least 5 ways to record what happened plus 14 private reporters (4 named `HeldReporter`),
  4 private `Chain()` graph helpers, and 9 of the 16 TestSupport helpers are used by one project only. 201 direct `Journal.New/Continue` calls flush
  to disk, against 15 uses of `QuickJournal`.
- **Time.** `FakeTimeProvider` is dominant. `ScriptedRun.Advance` appears 6 times in the core's tests. `InstantClock` never appears outside its own
  package's tests.
- **Flakiness risks.** Disk-bound timeouts (201 flushing journals, one test marked `DiskHeavy`). Two tests move a fake clock without a pump
  (`PlainTextReporterTests:313`, `PlainTextJournalTests:39`). A GC-dependent test (`ReporterTests:272`). A process-wide event listener with no
  `[NotInParallel]` (`GracePeriodTests:327`).

### Capabilities with no intent test
- A settle flushed to disk before its dependents start, in a whole run. Today this is pinned only on the step core; the whole-run tests prove
  "written", not "flushed".
- Reading journals of every entry kind and ending written earlier. The only fixture lacks `setAside`, `checkpointCleared`, Cancelled, Unexpected,
  any outcome other than Incomplete, a died run and a torn last line.
- One graph run concurrently. One limit named on both a task and its ancestor. A third Ctrl+C after two.
- A second process refused while a journal is held.
- Display:
  - the journal-failure STOPPING banner;
  - no banner below 60×15;
  - the "N more" wording;
  - durations in hours;
  - a resize to a larger terminal;
  - the fallback replaying the event it was drawing;
  - Auto choosing the display on a real terminal. This one cannot be tested: `AutoReporter` reads the process's own console.
- Testing package:
  - the harness clock taking the later of concurrent delays;
  - `PumpUntil` returning false at its limit;
  - planted checkpoints publishing no event;
  - cleared `StatusText`/`WaitingText`;
  - argument checks.

## 3. Target architecture

The target is the hindsight design (`03-hindsight-design.md`), revised where the code showed a constraint it missed. ADR 0015 puts progress and the
counts beyond the kept on the task's own sample, written off the loop, so a task's state cannot be one record: it is one loop-owned record plus that
sample, with the kept rule as one type both use. `Dagline.Spectre` sees only the public API, so the two reporters cannot share formatting code. Only
selection moves onto the snapshot; wording stays with each reporter, as CODING_STANDARDS already says.

### Modules
`src/Dagline` stays one public namespace. Internal code is grouped in folders by module (today only `Loop/` is a folder).

| Module | Responsibility | Today's types (main) |
|---|---|---|
| Graph | Builds a graph from handles and validates it once into an indexed, immutable form | GraphBuilder, Node/TaskNode/GroupNode, NodePath, Graph, GraphValidation, DependencyCycles, TaskDependencies |
| Rules | Answers questions of the closed sets and the graph as pure functions | NodeStatusRules (+Extensions), DependencyKindRules, RollUp, UnmetDependencies, Continuation, Slots, HeldTasks |
| Engine | Owns one run: the step core reduces inputs to ordered effects; the loop carries them out through the host | Loop/StepCore, RunLoop, Inbox, Input, Effect, Run, Runner, RunSettings |
| Task side | The context a body gets: kept reports become inputs, progress and counts go on the task's sample | TaskContext, LoopTaskRun, TaskSample, the new KeptLines |
| Task record | One loop-owned home for a task's status, outcome and checkpoint | TaskInstance, the new Outcome |
| Journal | File, codec with pinned names, lock, trim, one fold, listing | JournalFile, JournalEntry, JournalJson, JournalFold, JournalLock, Journals |
| Read model | Snapshot types, events, reporter contract, one snapshot builder reading a narrow view of engine state | Snapshot, NodeSnapshot, RunEvent, SnapshotTaker, CurrentSnapshot, IReporter |
| Reporter delivery | A queue per reporter, drop, reporter wait | Loop/HostedDelivery |
| Plain text | The plain-text reporter and its wording | PlainTextReporter, PlainTextLines, CountsText, DurationText |
| Console stop | Ctrl+C/SIGTERM to a drain or a stop | ConsoleStop |
| Dagline.Spectre | Frames from snapshot and size, kept apart from terminal driving; fallback; summary | (as today) |
| Dagline.Testing | Scripted run on the host seam, harness on it, instant clock | (as today) |

### Structural choices and the alternative rejected for each
- **The plain-text reporter stays in core.** Rejected: its own package. An app with no display would then need two packages for basic output.
- **Kept lines are one internal type** (C-2). Rejected: a task-owned record for every report that is not an event, which ADR 0015 already rejects.
- **Summary selection moves onto the snapshot, and wording stays per reporter** (C-5). Rejected: a public formatting helper that both reporters
  call. It would put wording on the public surface that CODING_STANDARDS keeps with each reporter.
- **Journal names are pinned with attributes** (C-1). Rejected: a hand-written serialiser. It is more code for the same guarantee, and it costs
  the source-generated, trim-safe context.
- **Module folders inside one namespace.** Rejected: separate assemblies or namespaces. There is no boundary to protect that the folders and the
  read-model rule do not already give.
- **The read model is handed a narrow view** (C-6). Rejected: building snapshots from events. ADR 0010 rule 3 keeps the snapshot with Dagline.

### Dependency direction

```mermaid
graph LR
  Graph --> Rules
  Rules --> Engine
  TaskSide["Task side"] -->|inbox, sample| Engine
  Engine --> TaskRecord["Task record"]
  Engine --> Journal
  Engine --> ReadModel["Read model"]
  Engine --> Delivery["Reporter delivery"]
  ReadModel --> Graph
  ReadModel --> Rules
  PlainText["Plain text"] --> ReadModel
  Spectre["Dagline.Spectre"] --> ReadModel
  Testing["Dagline.Testing"] --> Engine
  ConsoleStop["Console stop"] --> Engine
```
The read model never depends on Engine, Task record or Task side types. It sees a narrow read-only view handed to its builder. Journal depends
on nothing but its own codec; reconciliation with the graph stays in Rules (`Continuation`).

### Core domain types
These use the glossary terms: Graph, Node, Task, Group, Path, Segment (stays a validated string under one rule, `NodePath.IsSegment`),
Dependency, Limit, Slot, Status, Roll-up (`TaskCounts`), **Outcome** (one internal value: message, detail, warnings, failure kind and blocked cause; the status stays beside it on the task's record),
**KeptLines**, Run, Step, Input, Effect, Drain, Stop (with a **reason**), Grace period, Run outcome, Progress, Waiting, Host, Scripted run,
Checkpoint, Reporter, Event, Snapshot, Dropped, Reporter wait, Journal, Earlier success, Set aside, Durability, Description.

### External surface
The surface is unchanged except for:
- an addition: `StopState` gains the reason Dagline stopped the run (C-5);
- answers for the summary's shared selection rules (C-5), including whether a journal error leaves the journal showing died, on the `RunEnded` event, since the snapshot does not carry the journal error;
- an optional removal: `JournalWriteException.Snapshot` (C-9).

The file format is unchanged byte for byte, with names pinned in code (C-1). Exit codes stay 0–3.

### Canonical approach per recurring concern
These are the hindsight design's choices, confirmed by the consistency inventory in section 6. The approach for errors, validation, configuration,
logging, DI, async and time already holds in production code. What still has to move is mapping (the outcome copies, C-3), defaults defined twice
(C-8) and the tests (T-3 to T-7).

### Test architecture
Each seam pins a different kind of behaviour:
1. A whole run on the public API, with `InstantClock` or no clock where time is not the subject.
2. `ScriptedRun` for anything order-dependent: stop, drain, grace period, limits, reporter lag, mid-run reads.
3. `StepCore` effect lists for the effect order the ADRs require, plus the slot-try cost guard.
4. Journal compatibility fixtures for the file format.
5. The forced display over a scripted console for frames.

The shared helpers:
- one recording reporter, with an optional hold;
- one held-body helper for scripted runs;
- `QuickJournal` as the default journal, with real flushes only in `[NotInParallel(DiskHeavy.Key)]` durability tests;
- `TemporaryDirectory`;
- the two documented hooks.

A helper used by one project lives in that project. Plain-text wording is asserted only where the plain-text reporter is the subject.

## 4. Actual vs target

The actual module graph, from a type-reference scan of all 113 core files (`04-dependency-graph.md`, with the full slice matrix there):
- The graph slice depends on almost nothing.
- Every other slice reaches nearly every other one; the loop slice is the heaviest (38 references to the read model, 29 to the graph, 20 to the
  journal).
- `StepCore`, `RunLoop`, `Run`, `Runner` and `Continuation` sit outside every cycle, and nothing points back at them: the loop's direction is right.
- One 40-file cycle spans the graph, task side, loop, read model and journal. Its hinge is `TaskBody` → the concrete `TaskContext` → `LoopTaskRun`.

| Target says | Actual | Finding |
|---|---|---|
| A task's outcome is one value its record owns; the kept rule is one type | 7 shapes, fields copied hop by hop, kept rule at 3 sites on 2 threads, checkpoint in 2 cells | F1 |
| Reporters select summary content by snapshot rules and own only the wording | Selection is restated in both reporters; the stop reason is inferred twice; 4 parity breaks | F2 |
| One test approach and one set of helpers; order-dependent tests scripted | 7+ ways to drive a run; 201 flushing journals; about 29 order-dependent tests on the pool | T1, T2 |
| Journal names pinned in code; every entry kind and ending in fixtures | Names come from C# members; 1 fixture with 6 of 8 kinds | F6, T-1 |
| The read model depends on graph and rules only | `SnapshotTaker` → `TaskInstance`/`Slots`/`TaskSamples`; snapshot types → `ProgressSample`; `RollUp` keyed on public events | F4 |
| A grace period's duration travels with its effect; one stop guard | Duration stored in core and loop; a pre-cancelled token reaches `ApplyStop` past the guard | F5 |
| The step core is pure | It reads `Environment.UserName`/`MachineName` (StepCore.cs:71-72) | C-8 |
| Glossary covers the engine's vocabulary | Input, effect, inbox, sample, step core, set aside, kept and let go are missing; "input" is an _Avoid_ term | F8 |
| Internal code in module folders | One flat folder of 113 files plus `Loop/` | F3 (left for later) |

## 5. Concept inventory

| Concept | Representations (types, counted) | Where its rules are decided | Names in use (departures from GLOSSARY.md) | Unified form (one sentence) | Work item |
|---|---|---|---|---|---|
| **Node** | 9+: builder handles (`Node`/`TaskNode`/`GroupNode`), `BuiltNode`/`BuiltTask`/`BuiltGroup`, `int` position, `NodePath`, journal `string`, `TaskInstance`, `NodeSnapshot`, per-position side stores (`TaskSamples`, `TaskCheckpoints`, RollUp arrays, SnapshotTaker arrays), Spectre `GroupsPane.Family` | Task/group split tested 3 ways (`is TaskNode` Graph.cs:48, `is BuiltGroup`, `IsGroup` x8 in Spectre); ancestry walked in 5 places (Node.cs:62, Graph.cs:33-56, BlockedTasks.cs:75, GroupsPane.cs:88) | `Node`, `handle`, `upstream`, `dependent`; "handle" is a glossary _Avoid_ for Checkpoint, used here in another sense | One shape per layer (handle, built node, engine task state, view), with ancestry computed once at build and read everywhere else. | C-6 (read model stops reading `TaskInstance`); the other shapes none: left alone, one per layer, each with one job |
| **Path / Segment** | `NodePath` (public); `string` in 5 entry records and 4 `JournalFold` dictionaries; `Graph.Positions`; `Node.ValidPath`; segment is a `string` | Segment validity once (`NodePath.IsSegment` NodePath.cs:85); path to `string` at ~9 sites (StepCore.cs:325,619,773,774; JournalEntry.cs:99,108; JournalFold.cs:99,111; Continuation.cs:50) | `Path`, `NodePath`, `segment`; no `Id`/`Key` misuse | `NodePath` everywhere in code, `string` only inside the journal codec. | none: left alone; the string is the file format and each conversion is a one-liner |
| **Dependency** | 4: `DeclaredDependency`, public `Dependency`, `Upstream(int, Kind)`, reverse index in `UnmetDependencies`; `DependencyKind` enum | Merge (`DependencyKindRules.Strongest`), met (`NodeStatusRules.Meets`, only place), block cascade (UnmetDependencies.cs:92), keep rule (Continuation.cs:131) | `Upstream`, `Dependent`; **`Prerequisite`** (Continuation.cs:90-133) not in glossary; `Input` reuses an _Avoid_ word in an unrelated sense | One kind enum and one "met" rule, shapes per build stage. | none: left alone; each rule already has one home |
| **Limit / Slot / Held** | Limit: `LimitName`, `string` keys, `int` index, limit-set index, `LimitUse`, sizes in `LimitSizes` and again in `StepCore._limits`. Slot: no type, counts in `Slots`. Held: split over `HeldTasks` and `StepCore._ready` | Fit: `Slots.Take`; full: `LimitUse.AreAllHeld` (once); name-to-size built twice (LimitSizes.cs:57, StepCore.cs:125-127); Spectre Header.cs:61 equates held with Ready | "hold" has 4 senses (holds a limit, held task, held events, Spectre count); `HeldTasks` says "waiting" (collides with **Waiting**); journal `Cap` and header "cap" (_Avoid_ of Max running tasks; journal name frozen by format) | A ready task is held when `Slots.Take` refuses it; the snapshot says so rather than the header inferring it. | none: left alone; the `_ready`/`HeldTasks` split is the linear-start design of #82, and `Cap` is frozen by format. T-4 rebinds the tests |
| **Status and Settled** | `NodeStatus`; `TaskInstance.Status`; `RollUp.StatusOf`; `NodeSnapshot.Status`; event/entry fields; `JournalFold._lastStatuses`; `StepCore.Life` reuses `Running` | `CanMoveTo` (NodeStatusRules.cs:20), bypassed by `EarlierSuccess` and `JournalFold.Add` (replays), and by `StayReady` (never published: not a defect); settled set written out in 4 places; status order written 5 times | `StatusText` means progress text; `Palette.Working` for Running; no _Avoid_ hits | `IsSettled` and `CanMoveTo` decide; each listed order is a reader's display order, not a rule. | none: left alone; the orders serve different readers and StayReady is unpublished. Cancelled-vs-failed is in C-3 |
| **Roll-up** | `RollUp`, `StatusCounts`, `TaskCounts` (public), `TaskCounts.OfOneTask`, `JournalFold.LastStatusCounts` | Split across RollUp, NodeSnapshot (`IsWaiting`, `IsEarlierSuccess`), TaskCounts, Snapshot (run warnings summed, Snapshot.cs:221), BlockedTasks (wholly blocked from `Counts.Total`) | `Counts`, `tally` (3 senses), Spectre `GroupsPane.Totals` (_Avoid_ "totals") | `RollUp` is told each status move (from, to) and owns group counts; views read its counts. | C-6 |
| **Outcome** | 7: internal `Dagline.TaskOutcome` (how a body ended), `TaskInstance` fields, `NodeSnapshot` fields, `TaskSettledEntry`, public `Dagline.Testing.TaskOutcome`, `Input.BodyEnded`, `TaskChange` | Applied in `TaskInstance.SettleWith`; copied hop by hop (TaskInstance x2, NodeSnapshot copy, `TaskSettledEntry.Of` JournalEntry.cs:97); cancelled-vs-failed in 4 places (TaskOutcome.cs:59,69; StepCore.cs:376; TaskInstance.cs:145) | Two types named `TaskOutcome` with different meanings | One internal `Outcome` owned by the task instance, passed whole; the body's end is `BodyEnding`. | C-3 |
| **Warning / kept lines** | `TaskInstance` (3 fields), `TaskSample` (2), `WarningAdded`, `InputKind.WarningKept`, `NodeSnapshot`/`TaskSettledEntry` `Warnings`/`WarningsOmitted` | The 100-kept rule in 4 places (TaskSample.cs:88,116; TaskInstance.cs:193,200,393); omitted-count wording in both reporters (PlainTextLines.cs:269, Summary.cs:227) | `Kept`, `Omitted`, `CountsBeyondKept`: not in glossary | One internal `KeptLines` (first 100 + omitted count) on both sides. | C-2 |
| **Run** | 12+: `Run`, `Runner`, `RunLoop`, `StepCore`, `RunMilestones`, `Snapshot` run fields, `RunResult`, `RunStarted`/`RunEnded`, their entries, `JournalRunSummary`, `RunSettings`/`RunOptions`, `ScriptedRun` | Entry points `Runner.Start/RunAsync`, `Run.Start(host)`, `ScriptedRun.Start` | `RunResult`/`Run.Result` ("Result" is an _Avoid_ of Outcome/Run outcome); `LoopTaskRun` is not a run; loop unit is a "turn" beside "step" | The `Run` handle over one loop (ADR 0016, 0015). | none: left alone; each type is a different layer; renaming public `RunResult` is breaking for no behaviour |
| **Run outcome** | `RunOutcome` and 8 carriers; parallel `JournalEnding` (Complete, Incomplete, Stopped, InUse, Died) | Decided once (StepCore.cs:717-720); mapped in `JournalSummary.EndingOf`, `ToExitCode`, Spectre `Summary.Outcome`, `NameText`; "journal error without Unrecorded means died" in both presenters (PlainTextLines.cs:116, Summary.cs:51) | `JournalError`, `_writeFailure`, "not recorded" for one idea | Decided once in the core; stored names pinned in the codec; presenters read answers. | C-1 (stored names), C-5 (presenter rules). Closed end-outcome enum dropped by the user |
| **Stop / Drain / Grace period** | Stop ~14 carriers (`StopState`, `StopRequester`, milestones, `Life.Stopping`, `_stoppedBeforeTheStart`, inputs, event, effect, RunLoop token fields, ConsoleStop); `DrainState` and kin; grace in `RunOptions`, `RunSettings`, `StopState`, `RunLoop._gracePeriod`, `StepCore._gracePeriod` | `StepCore.Stop/Drain`; unlimited grace decided in 4 places (GracePeriodRules.cs:12, StepCore.cs:850, RunLoop.cs:343, PlainTextLines.cs:135); early-cancelled token takes a separate path (StepCore.cs:359 vs :823); `StopRequester.Dagline` read as "journal failed" in StopBanner.cs:48 and PlainTextLines.cs:131 | `App` where glossary says operator; grace end has 3 names (grace end, `GracePeriodOver`, let go); "stopped waiting" (_Avoid_) in TaskOutcome.cs:27 | The core owns the grace period and the stop reason; the effect carries the duration; the snapshot states why Dagline stopped. | C-7, C-5 |
| **Checkpoint** | 5 stores of the text: `TaskInstance.Checkpoint`, `TaskCheckpoints._texts`, `CheckpointSave`, `JournalFold._checkpoints`, Testing harness fields; entries `CheckpointSaved/Cleared` | Loop writes the second copy (RunLoop.cs:245) and picks the refusal exception (RunLoop.cs:235-242); "kept until success" only in the fold (JournalFold.cs:129) and restated in TaskHarness.cs:244-247; refusal in 3 places, 2 messages | none | The core owns the text and the refusal; the answer effect carries what the loop needs. | C-4 (refusal semantics unchanged); C-9 removes `JournalWriteException.Snapshot` |
| **Snapshot** | `Snapshot`, `NodeSnapshot`, `ISnapshotSource`, `CurrentSnapshot` (published vs current), `SnapshotTaker`, `SnapshotChange`, `SnapshotJournal`, `RunMilestones` | `SnapshotTaker.Take`; two `LayProgressOver` methods implement ADR 0015's two different rules (left alone) | "published" vs "current" not in glossary | One builder in the read model, fed by a narrow internal view of engine state. | C-6 |
| **Event** | `RunEvent` + 9 subtypes; `Effect.Publish`; `StepCore._heldEvents`; Spectre `HeardEvents` | Order: `StepCore.Publish/Hold/PublishHeld` (events wait for their write) | none | A closed set published after its write lands. | C-8 (reporter switches lose silent defaults) |
| **Reporter / Dropped** | `IReporter`, `HostedReporter`, `HostedDelivery`, `PlainTextReporter`, Spectre `AutoReporter`/`Display`/`SpectreReporter`; TestSupport `RecordingReporter`, `PausedReporter` + 14 private test reporters | Drop decided in one class (`HostedReporter.Drop`/`DropIfBusy`, HostedDelivery.cs:213-248) | "let go" for a drop (4 senses overall); Display "abandon"; "busy" (_Avoid_ of Working); `_finished` reuses a journal term | One delivery queue per reporter; one recording reporter (optionally held) in tests. | T-6 (test helpers); code none: left alone, one class already decides |
| **Journal** | ~20 types: `Journal` (choice), `JournalFile`, `JournalFold`, 8 entry records, listing types, `JournalLocation/Id/Lock`, `Journals`, 5 exceptions; two flush enums (`JournalDurability`, `JournalFlush`) | Codec `JournalFile.ReadEntry` + `JournalJson`; one fold; flush rule in one file; description normalised twice (Journal.cs:66, JournalFold.cs:34 for older files) | public `Journal` is the choice, not the record | One codec with pinned names, one fold, fixtures for every version. | T-1, T-2, T-3, C-1 |
| **Earlier success / Set aside** | Earlier success 5 (`TaskInstance._isEarlierSuccess`, `TaskCounts.EarlierSuccesses`, `NodeSnapshot.IsEarlierSuccess`, `Continuation._kept`, `JournalFold.EarlierSuccessAt`); set aside 5 (`Continuation.SetAside`, `SetAsideEntry`, `JournalFold._setAside`, `Snapshot.SetAside`, `SnapshotJournal.SetAside`) | What counts: `JournalFold.EarlierSuccessAt`; kept: `Continuation.KeepRule`; shown: NodeSnapshot.cs:110 (a different question from KeepRule: not a bug) | **Set aside** has no glossary entry | Fold says what was earned, `Continuation` what is kept; the outcome comes back whole from the fold. | C-3 (outcome returned whole); rules none: left alone, each has one home |
| **Summary** | Spectre `Summary` and `PlainTextLines.Summary`; `JournalSummary`/`JournalRunSummary` reuse the word for listing records | Built twice from the same facts; "left for a later run" restated (Summary.cs:126-140, PlainTextLines.cs:176-180); journal-error line choice restated | "Summary" names two things | Each reporter words its own summary from snapshot answers the core decides. | C-5 |
| **Progress / Sample** | `TaskSample`, `TaskSamples`, `ProgressSample` (in `Loop/`), `TaskInstance` progress fields, `NodeSnapshot.StatusText/Count/Total` | Frozen at settle (`StepCore.FreezeSampleOf`); laid over snapshots by the two ADR 0015 rules; never journalled | Public API says `StatusText`, never "progress"; "sample" also names `samples/`; Header.cs:39 "percent" (_Avoid_) | Task side writes its sample; the read model owns `ProgressSample`. | C-6 |
| **Host / Scripted run** | `IRunHost` (public seam, ADR 0015), `ThreadPoolHost`, `ManualHost`, `ScriptedRun`, `Doorbell`, `ScriptedClock`, `TaskHarness` | `IRunHost.CompletionOptions`; `ScriptedRun.Pump*/Finish` | `ManualHost` ("manual" is an _Avoid_ of Scripted run); "pump", "turn" not in glossary | The ADR 0015 host seam with two implementations. | none: left alone (ADR seam, two real hosts); T-4, T-5 move tests onto it |

### Concepts the glossary lacks

- **Set aside**: An earlier success that a continued run does not keep, because an After-upstream is not an earlier success, so the task runs again. _Avoid_: Discarded, invalidated, reset
- **Position**: A node's place in declaration order, counted from the top of the tree down; the engine's handle on a node. _Avoid_: Index, ordinal, priority
- **Kept lines**: The first 100 detail lines or warnings of a task that Dagline keeps, with a count of those omitted beyond them. _Avoid_: Buffer, truncated, capped
- **Sample**: A task's own latest progress and counts beyond the kept lines, written by the task side and read when a snapshot is taken, not posted to the loop. _Avoid_: Poll, tick, report
- **Input**: One thing the run's loop takes from its inbox and applies in one step (a task's report, a drain, a stop, a timer, a write answer). _Avoid_: Message, command, event
- **Effect**: One thing a step asks the loop to carry out, in order (start a body, write the journal, publish an event, start a timer). _Avoid_: Action, side effect, command
- **Never reached**: Said of a task still pending or ready when its run ends. _Avoid_: Skipped, not run, unreached
- **Journal paths not in graph**: Paths a continued journal records that the run's graph does not have; kept in the journal, not run. _Avoid_: Orphans, stale tasks
- **Died**: Said of a run its journal shows started but never ended, while no run holds the journal. _Avoid_: Crashed, aborted, killed
- **Deadline**: The time a stop's grace period ends. _Avoid_: Timeout, cutoff
- **Upstream / Dependent**: The two ends of a dependency: the node depended on, and the node that depends on it. _Avoid_: Parent, child, prerequisite

## 6. Consistency inventory

| Concern | Approaches found | Count of each | Canonical choice (ADR first, then hindsight design, then dominant) | Sites to migrate | Work item |
|---|---|---|---|---|---|
| **Error handling** | Before a run: typed exceptions (`GraphException`, `RunConfigurationException`, journal exceptions) and BCL argument exceptions; BCL exceptions at public members (`InvalidOperationException`, `KeyNotFoundException`, `FormatException`); during a run: data on `RunResult`/`RunEnded`; catches: unfiltered at boundaries, filtered by `FileSystemFailure.Is`, specific types; switch defaults two styles | throws: 60 BCL `ThrowIf*`, 11 hand-written argument, 7 `InvalidOperationException`, 17 journal exceptions; 2 public exceptions not under `DaglineException`. Catches: 13 unfiltered, 13 filtered (12 `FileSystemFailure`, 1 type list), 12 specific. Switch defaults: 6 `ArgumentOutOfRange`, 1 `Unreachable` | Hindsight: typed exceptions before a run, outcomes and `RunResult` errors during; one catch-all at each consumer-code, body, loop boundary (all 13 qualify) | `JournalWriteException.Snapshot` built at Loop/RunLoop.cs:241, read nowhere; "one of several types" written two ways (Journals.cs:68 vs :135); `DaglineException` doc overstates its reach (DaglineException.cs:3-9) | C-9; the rest none: left alone (behaviour correct, style nits) |
| **Validation** | BCL `ThrowIf*`; internal `Arguments.ThrowIfAnyNull`; hand-written `if ... throw`; local `ThrowIf*` helpers; aggregated problems (`GraphProblem` records vs `string` lists); `RunOptions` checked at three timings (setter, aggregated at `Run.Start`, single at `Run.Start`) | 57 BCL, 3 `Arguments`, 4 hand-written, ~12 local helpers; 2 aggregate shapes + `UnreadableJournal` data; 3 timings | Hindsight: glossary value types validate once; options validate once into settings | Index guard twice (Graph.cs:95-96, ChunkedList.cs:97-98); `RunOptions` reference setters throw at once (RunOptions.cs:46,68,110,131) while value setters wait for `RunSettings.From` | none: left alone; moving the throw point changes public behaviour for no defect |
| **Mapping** | One converter per pair for 18 of 20 pairs; inline entry construction; repeated `NodePath.ToString()`; outcome copied hop by hop; ADR 0006 restated in Testing | 20 sites; 7 inline `new XEntry(...)` in StepCore.cs; ~9 path conversions; 4 outcome hops | Hindsight: engine state to snapshot by one builder; entry to JSON by one codec; outcome to entry in one place | TaskInstance.cs:61,80; NodeSnapshot copy constructor; JournalEntry.cs:97 (`TaskSettledEntry.Of`); JournalJson (names) | C-3, C-1 |
| **Configuration and defaults** | Two options records: `RunOptions` (non-null defaults) vs `SpectreOptions` (null means default); defaults defined twice; ambient reads in the core | 2 records; 2 doubled defaults (`FlushedToDisk` Journal.cs:61,113; timer maximum ClockWaitRules.cs:15 vs Testing/InstantClock.cs:44); 3 default-clock definitions; 1 ambient read site (`Environment.UserName/MachineName` Loop/StepCore.cs:71-72); 0 environment variables | Hindsight: options records only, no ambient reads in the library | Loop/StepCore.cs:71-72 (read in `Run.Start`, pass in settings); Journal.cs:61,113; ClockWaitRules.cs:15 vs InstantClock.cs:44 only if reachable | C-8 |
| **Logging** | None; one `Debug.Assert` | 1 (Spectre/Display.cs:135) | Hindsight: none; reporters and the journal are the diagnostics | none | none: left alone, consistent |
| **DI / data access / transactions / auth / caching** | Absent; persistence is the journal file only | 0 hits each | ADR 0013: no DI; hindsight: the journal is the only data access | none | none: left alone, consistent |
| **Async and cancellation** | `ConfigureAwait(false)`; sanctioned `ConfigureAwait(true)` host-resume sites; one custom awaiter without it; async methods without a token; two token sources never disposed; `Register` vs `UnsafeRegister`; three ways onto the pool | 8 `false`, 6 `true` (all sanctioned, ADR 0015), 1 bare (Loop/RunLoop.cs:130, custom awaiter); 3 non-exempt token-less async methods + 1 private; 2 undisposed CTS; 1 + 1 registrations; 3 pool mechanisms | ADR 0015 (host resume) + CODING_STANDARDS; hindsight: posting never blocks, token last | none in behaviour; the standard's wording does not name RunLoop.cs:130, HostedDelivery.DeliverAsync, RunLoop.RunAsync, TaskHarness.cs:233,258 | none: left alone; behaviour is correct, the gap is in the standard's text |
| **Concurrency primitives** | `lock` on a `Lock _gate`; `Interlocked`; `Volatile`/`volatile`; `ConcurrentQueue`; `TaskCompletionSource`; `Monitor` (Doorbell) | `lock` 33 in 9 files (8 on `Lock`, 1 on `object` with reason); `Interlocked` 10/4; `Volatile` 10/4; `ConcurrentQueue` 2 files; TCS 3 files; 5 files use 2+ mechanisms | Dominant: `lock` on `Lock _gate`; hindsight: no locks outside the inbox and samples, except reporter-side and test-clock code | none (each multi-mechanism file has a reason) | none: left alone |
| **Time and clock** | Injected `TimeProvider` everywhere in src; loop reads once per timed input (Loop/RunLoop.cs:139); journal creation reads before the loop (JournalFile.cs:71); reporters read their own provider; BannedSymbols. Tests: `FakeTimeProvider` advanced on the test thread vs `ScriptedRun.Advance` vs `InstantClock` | src: 4 `GetUtcNow` sites, 0 raw clock APIs. Tests: `FakeTimeProvider` 94 refs/20 Core files, 5/3 Spectre; `ScriptedRun.Advance` 6/3; `InstantClock` 0 in Core and Spectre; clock-read-count asserts 4 | ADR 0015 (one read per input); CODING_STANDARDS: `InstantClock` where time is not the subject | Tests: RunLoopTests:70,:91, RunTimeTests:55, CheckpointSaveTests:197 (clock-read counts); fake clock moved with no pump (PlainTextReporterTests:313, PlainTextJournalTests:39) | T-5, T-7 |
| **Test structure and data** | Drive: `Runner.RunAsync`, `ScriptedRun.Start`, `Runner.Start`, `TaskHarness.For`, `DisplayRun`, direct `StepCore`. Hold: `PausedBody`, `StoppedBody`, inline TCS, infinite delay, `ManualResetEventSlim`. Observe: `RecordingReporter`, `PausedReporter`, private reporters, `StringWriter`, screens. Journals: direct `Journal.New/Continue` vs `QuickJournal`. Graphs: inline vs private `Chain` helpers | RunAsync 330/50 Core; ScriptedRun 146/24; StepCore 15/2 (sanctioned). PausedBody 190/34 + 72/13; inline TCS 21/11 Core, 18/4 Testing; MRES 3. RecordingReporter 230/46; PausedReporter 3; 14 private reporters (4 `HeldReporter`). Journals: 205 direct calls in 18 Core files + 11 in 4 Spectre files vs `QuickJournal` 15; `[NotInParallel(DiskHeavy.Key)]` 1. `Chain` 4 private copies | CODING_STANDARDS _Tests_ and hindsight: whole runs by public API; `ScriptedRun` for order; `StepCore` only for ADR effect order; one recording reporter, one held-body helper, `QuickJournal` unless durability is the subject | 14 pool-run limit/stop tests and 7 sentinel tests; 14 live runs without a script; ReporterStopTests:139, ReporterWaitTests:384 and other private reporters; Spectre's 8 waiting-body sites; 4 `Chain` copies; durability tests unmarked (JournalDurabilityTests) | T-1, T-2, T-3, T-4, T-5, T-6, T-7, T-8 |
| **Naming and folders** | `src/Dagline` flat + `Loop/`, all one namespace; one type per file in 135 of 147; suffixes with mixed meanings (`Rules`, `Text`, `Kind`, `Summary`); overloaded words ("let go" 4 senses, "hold" 4, "tally" 3); two `TaskOutcome` types; _Avoid_ terms in code or text (`Cap`, "cap", "stopped waiting", "totals", "percent", `ManualHost`, `RunResult`) | 147 files; 11 multi-type files; 4 `Rules` types mixing rules and wording; `DisplayText.OneLine` and `LineBreaks.OneLine` identical; 7 _Avoid_ departures | Glossary terms (repo rule); hindsight: folders by module | Core `TaskOutcome` (TaskOutcome.cs:7) to `BodyEnding`; history-narrating comments (HeldTasks.cs:21-23, JournalFold.cs:33); `ProgressSample` and `SnapshotJournal` placement | C-3, C-6, C-8; the remaining names none: left alone (`Cap` is frozen by format; public renames are breaking for no behaviour) |

## 7. Findings

The findings are ranked by ongoing cost: how often the affected code changes, times the extra work each change takes. Change frequency comes from
the issue history in 01a/01b. Task reports and outcomes changed in #42, #50–#51, #103/#105, #111, PR #131, #146 and #150. Reporter output changed in
#45, #52, #59, #61–#66, #111, #112 and PR #131. Ending a run early changed in #46–#49, #92, #93, #108, #139 and #147. Tests changed with every one
of them.

### F1. A task's outcome and per-task state have no single owner (production code)

**Cause.** Yesterday's review kept `TaskInstance` as the one home of a task's status rules. The outcome it settles with, though, has no value type
of its own, and the kept rule has no type, so each hop copies fields and re-applies limits.

**Evidence.**
- Seven shapes of an outcome:
  - core's internal `TaskOutcome`, which in fact means how a body ended (`src/Dagline/TaskOutcome.cs:7`);
  - the `TaskInstance` fields;
  - `NodeSnapshot` and its hand-written copy constructor;
  - `TaskSettledEntry`;
  - the `Input.BodyEnded` payload;
  - `TaskChange`;
  - the public `Dagline.Testing.TaskOutcome` (05b).
- The 100-kept rule is enforced on the task side (`LoopTaskRun.cs:35,53` through `TaskSample`) and on the loop side (`TaskInstance.cs:193,200,393`;
  verified). Detail is split into lines 2–3 times along one path (04-s3).
- The checkpoint is held both in `TaskInstance.Checkpoint` and in `Loop/TaskCheckpoints`. The loop writes the second (`RunLoop.cs:245`, verified)
  and chooses which exception a refused save gets (`RunLoop.cs:235-242`). Both contradict ADR 0015's "the core decides".
- The cancelled-or-failed rule is split over `TaskOutcome.cs:59,69`, `StepCore.cs:376` and `TaskInstance.cs:145`.

**Symptoms.**
- Adding one kept report touches about 12 production files, and about 13 of its roughly 16 edits repeat another (08b).
- Two types share the name `TaskOutcome` with different meanings.
- `TaskHarness.cs:244-248` restates the rule that a success discards the checkpoint.

**Cost.** This is the area that changes most often, and each change pays the full hop count.

**Fixes:** C-2, C-3, C-4.

### F2. The two reporters each decide what the summary contains (production code)

**Cause.** Content selection is spread between snapshot members and each reporter's own code. CODING_STANDARDS keeps wording, number and duration
formats with each reporter, but not selection rules. Neither reporter can reach the other, since `Dagline.Spectre` sees only the public API.

**Evidence.**
- Selection rules implemented in both `PlainTextLines` and Spectre's `Summary`/`ProblemsPane` (04-s7, 04-s1-s6):
  - the journal-error line, and the rule "a journal error without Unrecorded means the journal shows died" (`PlainTextLines.cs:116`,
    `Summary.cs:51`);
  - the warnings section, including the earlier-warnings sum;
  - gating warnings to the later run;
  - blocked roots;
  - progress text.
- `StopRequester.Dagline` is read as "the journal write failed" at `PlainTextLines.cs:131` and `StopBanner.cs:48`; its only producer is
  `StepCore.cs:562` (verified).
- The status order is written out at 4–5 sites in different orders (`CountsText`, `TaskCounts`, Spectre `Tally`, Spectre `StatusBar`).
- The v0.1 rule that the summary shows the same content as plain text (#60) breaks in 4 places: "not reached", detail on cancelled tasks, group counts
  on blocked roots, and the error message.

**Symptoms.**
- A second reason for Dagline to stop a run would make the display print a false reason (08b, change 2).
- Every new outcome field or status edits both summaries.

**Cost.** High. Reporter output changes in nearly every feature.

**Fix:** C-5. Decision 1 (section 13) settles the parity breaks: two are bugs (B-1, B-2), and the rest are presentation that stays with each reporter.

### T1–T2. The test suite has parts but no shared approach, and two of its rules are not followed (tests)

**Cause.** Each feature's tests grew their own helpers. The test rules of #157/#158 (state the order and run once; `QuickJournal`) came after most
tests were written and were applied only to the tests those tickets named.

**Evidence.**
- 201 direct `Journal.New/Continue` calls that take the default durability (190 in 17 `Dagline.Tests` files, 11 in 4 Spectre test files) against 15 uses of `QuickJournal`, with one
  test marked `DiskHeavy` (grep, verified).
- About 29 order-dependent tests run on the pool or leave a run live without a script (15 engine tests; 14 journal and reporter runs).
- 7 tests add a sentinel task only to learn that an upstream has settled.
- 14 private reporter classes; `PausedReporter` copies `RecordingReporter`'s recording code.
- Four ways to put a run on a screen in the Spectre tests.
- 9 of the 16 TestSupport helpers are used by one project only.
- `TestSupport` passes `Dagline.Testing` on only through its own reference.

**Symptoms.**
- The known causes of flaky Windows CI: disk-bound timeouts, and clock races where a fake clock moves with no pump.
- Finding the tests for a capability means opening 3–7 files.

**Cost.** Every CI run, and every engine change that has to rely on the suite.

**Fixes:** T-3 to T-7.

### F6. The journal's on-disk names are implicit and thinly guarded (production code and tests; persisted data)

**Cause.** `JournalEntry` lets System.Text.Json take property names from record parameters. The stored statuses, failure kinds and run outcomes take
their names from public enum members. The remarks at `JournalEntry.cs:10-20` state the never-rename policy (verified), but nothing in code enforces it.

**Evidence.**
- Renaming a record parameter or a member of `NodeStatus`, `FailureKind` or `RunOutcome` changes the file silently.
- `tests/Dagline.TestSupport/JournalLine.cs` is a second place that knows the field names.
- One compatibility fixture with 6 of the 8 entry kinds, and 2 tests that read it (02b).
- There is only version 1 so far. A future version 2 header would be read into the version 1 header type first (inferred, 04-s5).

**Cost.** Rare change, but persisted data: a mistake breaks the compatibility promise in the README for every user.

**Fixes:** T-1, then C-1.

### F4. The read model depends on engine internals (production code)

**Cause.** The snapshot builder was written against the step core's own types, because both live in one flat namespace.

**Evidence.**
- `SnapshotTaker` uses `TaskInstance`, `Slots` and `TaskSamples`.
- `NodeSnapshot` and `SnapshotTaker` use `ProgressSample` from `Loop/TaskSample.cs`.
- `Snapshot` depends on `SnapshotTaker.cs` only because `SnapshotJournal` is declared there.
- `RollUp` decides what kind of change happened by switching on the public event type (04-s4, 04-dependency-graph).
- Together these close the 10-file read-model cycle, which sits inside the 40-file one.

**Symptoms.**
- A change to a task's internal state reaches the public snapshot's builder.
- `TaskInstance.StayReady` has to make a `TaskChange` that is never published, only so the counts move back. Verified to be unobservable, so this is
  no breach of ADR 0003.

**Cost.** Medium. It rides on every F1 change.

**Fix:** C-6.

### F5. Stopping keeps two copies of the grace period and two paths to the stop (production code)

**Evidence.**
- The grace period is stored in both `StepCore` (:69, :124) and `RunLoop` (:42, :67, :334) (verified).
- A token already cancelled at start is applied after the tasks become ready and before any starts, as ADR 0015 requires. It gets there
  through its own direct call to `ApplyStop` (`StepCore.cs:359-362`), not through the `Stop` guard (`:823`) that every later stop takes. The order
  stays; the second path goes (C-7).
- `ConsoleStop` keeps its own escalation state and never reads the run's.

**Cost.** Low to medium, but this is the area with the most past races.

**Fix:** C-7. The `ConsoleStop` behaviour is decision 2 (B-3).

### F8. The glossary lags behind ADR 0015 (docs)

**Evidence.**
- Input, effect, inbox, sample, step core, set aside, kept/omitted, let go, never reached, journal error, died, in use and unreadable are used in code,
  ADRs and docs, and are missing from the glossary.
- "Input" is an _Avoid_ term for Dependency.
- "Let go" names 4 things, one of them the glossary's "Dropped". "Hold" has 4 meanings.
- The message "stopped waiting" (`TaskOutcome.cs:27`) uses an _Avoid_ term, and the glossary's own **Cancelled** entry uses it too (05a, 05b).

**Cost.** Each new session names new code from a partial vocabulary.

**Fix:** the glossary draft in section 11, plus the renames inside C-3 and C-6.

### F3. A node has about nine representations, and the graph compiles in its constructor (production code; low cost)

**Evidence.**
- The handles, `BuiltNode`/`BuiltTask`/`BuiltGroup`, the int position, `NodePath`, string paths in journal records, `TaskInstance`, `NodeSnapshot`,
  side arrays by position, and Spectre's `GroupsPane.Family`.
- `Graph` is both the public list of handles and the internal compiled model; its compilation runs in its constructor (43 lines).
- Ancestry is walked by shared primitives (`Node.Ancestors`, `WithAncestors`, `NodesBeneath`) at about 10 sites, each asking a different question
  (verified).
- The name-to-size map of the limits is built twice (`LimitSizes.Given`, `StepCore.cs:125-127`).

**Cost.** Low, because the graph rarely changes. This is recorded so the next review need not rediscover it. No work item now, apart from the limit
map in C-8.

**Discarded as taste.**
- The 12 one-line forwarders on `TaskNode`/`GroupNode` are needed for typed fluent calls.
- `TaskContext`'s 498 lines are mostly XML docs for the public API.
- `Run`/`Runner` forwarding is the ADR 0016 convenience.

## 8. Test consolidation plan

The test track comes first and runs against unchanged production code. It adds characterization tests where intent is unprotected, moves tests onto stable seams, removes duplicates and converges on one set of helpers. Expected total: 655 → 644 tests. Coverage that must hold: every behaviour listed under each removed test's survivor. Mutation testing is not configured, so line coverage before and after is the measure. **T-1 waits for the `isOneARunRecords` bug fix** (section 13). The five behaviour fixes of wave 0 (B-1 to B-5) land before this track, so T-8 characterizes `InstantClock` as B-4 leaves it.

Snapshot `e400198`. All paths are relative to the repository root. Counts before the track: `tests/Dagline.Tests` 498 `[Test]`,
`tests/Dagline.Spectre.Tests` 67, `tests/Dagline.Testing.Tests` 86, `samples/Dagline.Samples.Batch.Tests` 4, total 655.

A test item changes only test code (`tests/`, `samples/*.Tests`). Every line number below was checked against the snapshot.

### T-1 Journal compatibility fixtures cover every entry kind and ending

**Track:** test. **Kind:** characterization.

**Current structure**
- There is one fixture, `tests/Dagline.Tests/CompatibilityJournals/20261111T041200Z-fa4fa4.journal`.
  - It has 9 lines and is copied to output by `Dagline.Tests.csproj:14` (`CompatibilityJournals\*.journal`).
  - The class comment of `JournalCompatibilityTests.cs:5-9` says 0.1.0 wrote it, with a generic user and machine, and that it is never regenerated.
- Two tests read it: `JournalCompatibilityTests.cs:16` (listing) and `:38` (continuation). `RunLoopTests.cs:235` also continues it.
- What the fixture holds, against the 8 kinds in `src/Dagline/JournalEntry.cs:26-33`:
  - 6 of the 8 kinds. There is no `setAside` and no `checkpointCleared`.
  - Statuses `Succeeded`, `Failed` and `Blocked`. There is no `Cancelled`.
  - Failure kind `Reported` only, with no `Unexpected`.
  - Outcome `Incomplete` only.
  - Every `detailOmitted` and `warningsOmitted` is 0, `limits` is `{}`, and both path counts are 0.
  - One run. No run without a `runEnded` entry, no torn last line, and a header that always has a description.
- Every other journal test is a round trip, so it cannot catch a rename made to the writer and the reader together.
- After the continuation at `:57`, nothing reads the file again. The file is now version 1 with entries in the current format appended.

**Target structure**
- Five new version-1 fixtures in `tests/Dagline.Tests/CompatibilityJournals/`, written by the current release (still format version 1), each named `<id>.journal`.
- The 0.1.0 fixture is left byte for byte as it is.
- The fixtures:
  1. **complete**: one run, every task succeeded, outcome `Complete`.
     - The header has no description.
     - `limits` is non-empty, such as `{"database":2}`.
     - One task settles with `detailOmitted` and `warningsOmitted` above 0, which takes more than `TaskSample.Kept` = 100 lines (`src/Dagline/Loop/TaskSample.cs:25`).
     - One task saves a checkpoint, clears it (`checkpointCleared`), then succeeds.
  2. **stopped, several runs**:
     - Run 1 is `Incomplete`: a task with an `Unexpected` failure and a task it blocks.
     - Run 2 continues it with a smaller graph. It writes a `setAside`, has `pathsNotInGraph` and `pathsNotInGraphUnsucceeded` above 0, and is stopped with a task that saved a checkpoint and then settled `Cancelled`. Outcome `Stopped`.
  3. **died**: a run killed after a `taskStarted` and a `checkpointSaved` of a task that never settled. It has no `runEnded`.
  4. **unrecorded**: a run whose settle write failed. Make it with `JournalWriteFailure.SettleOf("<task>")` around `Journal.New`.
     - It leaves no `runEnded` and no line for the failed settle.
     - Do not write a `runEnded` line with outcome `Unrecorded`. `RunEndedEntry.IsOneARunRecords` (`JournalEntry.cs:117-121`) and `JournalFile.cs:379` treat such a line as not written by Dagline.
  5. **torn last line**: a died run whose last line is cut inside the line, with no final line feed. `JournalCutter.Cut` gives such a cut.
- One fixture may cover several of these where its shape allows. Together they must cover all 8 entry kinds, all 4 settled statuses, both failure kinds and the three recorded outcomes. They must also cover an unrecorded run, a died run, a torn last line and a file with several runs.
- For each fixture, `JournalCompatibilityTests` has a listing test and a continuation test. The continuation test also lists the file again after the continuation has appended to it.

**Steps**
1. Write a throwaway generator: a local test that is never committed. It runs each graph on `Journal.New(dir, durability: JournalDurability.HandedToOperatingSystem)` with a `FakeTimeProvider` started at a fixed instant.
   - For fixtures 3 and 5, cut the file with `JournalCutter`.
   - For fixture 4, wrap the journal with `JournalWriteFailure`.
2. Replace the `"user"` and `"machine"` values in each `runStarted` line with `"operator"` and `"build-host"`, as the 0.1.0 fixture has. `StepCore.cs:71-72` reads them from `Environment`. Change nothing else. The id in the header must match the file name.
3. Check each fixture by eye against the list above and against `JournalEntry.cs` (field names, enum spellings).
4. In `JournalCompatibilityTests`, make `CopyOfVersion1Journal()` (`:73`) take an id. For each fixture, add:
   - **listing:** `Id`, `Created`, `Description` (null for fixture 1), `Runs`, `LatestRun` times, user and machine, `Ending` (`Complete`, `Stopped`, `Died`, `Died` and `Died` for fixtures 1 to 5), `IsFinished`, and `Counts` per status. For the died run, a task started and never settled counts as running, as `JournalListingTests.cs:132` shows for a round trip.
   - **continuation:** continue on `QuickJournal.Continue`, then assert what the run does with each entry:
     - earlier successes keep their message, detail, warnings and omitted counts, and their bodies do not run;
     - a cleared checkpoint is handed back as `""`;
     - the checkpoint saved before a stop or a kill is handed back to the task that reruns;
     - a set-aside task runs again;
     - the task whose settle write failed runs again;
     - the torn line is dropped, and the run appends after the last whole line (`JournalFile.cs:331-345`);
     - the run number and the outcome are right.
     Then call `Journals.ListAsync` again: the file lists with no entry in `Unreadable`, `Runs` one higher, and the new ending.
5. Extend the existing `:38` test to list the file again after it continues it. Do not touch the fixture.
6. Update the class comment of `JournalCompatibilityTests`. It names the 0.1.0 fixture and the fixtures the current release wrote, and says none is ever regenerated. Also delete the generator.

**What gets deleted:** nothing.

**Coverage before → after:**
- Entry kinds 6/8 → 8/8. Settled statuses 3/4 → 4/4. Failure kinds 1/2 → 2/2. Recorded outcomes 1/3 → 3/3.
- An unrecorded run, a died run, a torn last line, several runs, a header with no description, non-empty limits, non-zero path counts and omitted counts above 0: none → each covered.
- A re-read of a mixed-format file: none → every fixture.
- No test is removed.

**Notes**
- `docs/articles/compatibility.md:44` says the tests continue "a version 1 journal, checked in exactly as 0.1.0 wrote it". That stays true. Rewording it to mention the new fixtures belongs to a docs change, not this item.
- A byte-order mark stays covered by the round trip at `JournalHoldingTests.cs:222`. Reading a journal that is already a byte-order-mark fixture is out of scope here.

**Tests touched:** `JournalCompatibilityTests.cs:38` (the extra listing) and `:73` (the helper takes an id).

**Depends on:** the separate bug fix that stops `RunEndedEntry.IsOneARunRecords` (`src/Dagline/JournalEntry.cs:121`) being written into every
`runEnded` line: mark it `[JsonIgnore]` or make it a method. Without that fix, these fixtures would freeze the field into the format. **Size:** one session.

---

### T-2 A whole run shows each settle flushed before its dependents start

**Track:** test. **Kind:** characterization.

**Current structure**
- Flushing each settle is pinned only on the step core. `StepCoreEffectTests.cs:37` asserts "record settled prepare, flushed" and "record started load, not flushed", through the internal `StepCore`.
- The whole-run tests that copy the file mid-run see data handed to the operating system whether or not it was flushed. So they pin "written before", not "flushed before":
  - `JournalTests.cs:117` `A_settle_is_in_the_file_before_a_dependent_starts`
  - `KilledProcessTests.cs:39` (passes under both durabilities by design)
  - `CheckpointTests.cs:63`
- Flushes in a whole run are counted only as a lower bound: `JournalDurabilityTests.cs:24`, `byDefault.Count.ShouldBeGreaterThanOrEqualTo(8)` over two runs.
- Checkpoints are already covered. `CheckpointSaveTests.cs:17` (scripted) asserts that the save is not complete before the loop's turn (`:31`, `:35`). It also asserts `flushes.Count.ShouldBe(flushesBefore + 1)` once that turn has run (`:37`).

**Target structure:** a new file `tests/Dagline.Tests/SettleFlushTests.cs` with two scripted tests on `flushes.In(Journal.New(dir))`, where `flushes` is a `JournalFlushes` (TestSupport). Both are marked `[NotInParallel(DiskHeavy.Key)]`.
1. `A_settle_is_flushed_to_the_disk_before_its_dependents_start_and_before_its_event_is_published`
   - The graph is `prepare` (a `PausedBody`) → `load`, where `load` requires `prepare`.
   - The `load` body records `flushes.Count` and `JournalEntries.Read(file)` when it starts.
   - A small private reporter in the file records `(EventLine.Describe(event), flushes.Count)` for each event.
   - The script is: `Pump()`, note the count `c0`, `prepare.Release()`, `Pump()`, `Finish`.
   - Assert, as deltas from `c0` so the test does not hard-code the header's flushes:
     - when `load` started, the count is `c0 + 1` and the entries contain "settled prepare";
     - the event "prepare: running -> succeeded" was handed with count ≥ `c0 + 1`;
     - the start of `load` added no flush: the count when `load` started equals the count at "load: ready -> running".
2. `A_failure_and_the_tasks_it_blocks_are_flushed_in_one_write_before_an_after_task_starts`
   - `a` fails, `b` requires `a`, and `c` comes after `a`.
   - When `c` starts, the count has risen by exactly 1 since `a`'s end was pumped, and the entries hold "settled a" and "settled b".

**Steps**
1. Write the two tests as above. Use `ScriptedRun` and no real-time waits.
2. Keep the private reporter to the one purpose of recording `(line, count)`. It is not a hold or wait helper, and T-6 does not fold it.

**What gets deleted:** nothing.

**Coverage before → after**
- "Settle flushed before dependents start or its event is published" in a whole run: none → test 1.
- The blocked tasks' settles flushed in one write: core only (`StepCoreEffectTests:77`) → also test 2.
- Checkpoint flushed before the save returns: already `CheckpointSaveTests:17`. Unchanged.

**Tests touched:** none.

**Depends on:** none. **Size:** small, one session.

---

### T-3 Tests not about durability use QuickJournal

**Track:** test. **Kind:** consolidation.

**Current structure**
- `CODING_STANDARDS.md` (Tests) says: "A test that runs on a real journal and is not about durability chooses `JournalDurability.HandedToOperatingSystem`, through `QuickJournal`". `DiskHeavy.cs:15` says the same.
- Default-durability calls (`Journal.New(`/`Journal.Continue(` not preceded by `Quick`):
  - **Dagline.Tests: 190 in 17 files.**

    | File | Calls |
    |---|---|
    | ContinueTests | 24 |
    | JournalListingTests | 23 |
    | JournalHoldingTests | 21 |
    | CheckpointTests | 19 |
    | SetAsideTests | 16 |
    | GraphDiffersFromJournalTests | 13 |
    | JournalTests | 12 |
    | PlainTextJournalTests | 10 |
    | RunLoopTests | 10 |
    | FailedJournalWriteTests | 9 |
    | JournalDurabilityTests | 9 |
    | KilledProcessTests | 7 |
    | CheckpointSaveTests | 5 |
    | SnapshotAnswerTests | 4 |
    | TaskCountsTests | 4 |
    | JournalDeletingTests | 3 |
    | JournalCompatibilityTests | 1 |

  - With the 15 `QuickJournal.` calls, that is the spec's 205 in 18 files.
  - **Spectre: 11 calls in 4 files.** `AsciiTests` 2 (`:90` via `JournalWriteFailure`), `GroupsTests` 2 (`:187`), `HeaderTests` 3 (`:114`), `SummaryTests` 4 (`:46`, `:89`, `:109`).
  - Some calls pass a durability argument explicitly. Single-line grep finds 8 `New` and 7 `Continue`. These are in `JournalDurabilityTests` and `KilledProcessTests`.
- `[NotInParallel(DiskHeavy.Key)]` is used once, at `KilledProcessTests.cs:8`.

**Target structure**
- Every test whose subject is not durability opens its journal with `QuickJournal.New`/`QuickJournal.Continue`. That includes composed choices such as `JournalWriteFailure.X.In(QuickJournal.New(dir))`.
- The durability tests stay on the default durability and carry `[NotInParallel(DiskHeavy.Key)]`. The keep-list:
  - `JournalDurabilityTests.cs:8` `By_default_a_journal_is_flushed_to_the_disk_...`
  - `JournalDurabilityTests.cs:58` `A_run_that_continues_a_journal_chooses_its_durability_afresh`. Its `FlushedToDisk` half stays.
  - `CheckpointSaveTests.cs:17` `A_save_completes_only_once_the_loop_has_written_its_entry_flushed_to_the_disk_...`
  - `CheckpointTests.cs:63` `A_checkpoint_saved_by_a_process_that_is_then_killed_is_handed_back_because_the_save_returns_once_it_is_on_disk`
  - `KilledProcessTests.cs:9` (already marked), and `:19` and `:39`, which are parameterised over both durabilities. The mark applies to the method.
  - T-2's two tests.
- `JournalDurabilityTests.cs:31` and `:80` already choose their durability explicitly or refuse one, so they stay as they are.
- Calls that test the factories' own argument checks stay as they are, because they make no journal file: `JournalTests.cs:108-113` and similar.
- `JournalTests.cs:117` moves to `QuickJournal`. It shows "in the file before", and T-2 now pins "flushed before".

**Steps**
1. Replace each default-durability call outside the keep-list and the argument checks with `QuickJournal.New`/`Continue`. Keep the description argument where there is one. `QuickJournal.New` takes only a directory today. Where a test passes a description (for example `PlainTextJournalTests.cs:34`, `SummaryTests.cs:46`), either use `Journal.New(dir, description, JournalDurability.HandedToOperatingSystem)` or add an overload `QuickJournal.New(directory, description)`. The overload is preferred, since it keeps "quick" spelled once.
2. Add `[NotInParallel(DiskHeavy.Key)]` to each test on the keep-list.
3. Acceptance check by grep: `grep -rnE '(^|[^k])Journal\.(New|Continue)\(' tests` returns only lines in keep-list tests, argument checks and `QuickJournal.cs`.

**What gets deleted:** nothing.

**Coverage before → after:** the same tests, and every assertion unchanged. `QuickJournal.cs:8` says that "every entry reaches the file at the same moments as with the default", so file contents, listings and continuations do not change. Durability stays pinned by the keep-list.

**Tests touched:** about 50 to 60 tests in the 21 files listed, each a one-token change.

**Depends on:** T-1, T-2. **Size:** one session (mechanical).

---

### T-4 Limit, max-running-tasks and stop tests in Dagline.Tests state their order and run once

**Track:** test. **Kind:** rebinding.

**Current structure**
- `CODING_STANDARDS.md` (Tests): "A test of a drain, a stop, the grace period, a limit, the max running tasks ... is one scripted run, through `ScriptedRun`".
- Today 15 such tests run on the thread pool (`Runner.RunAsync`). They control order by releasing `PausedBody`s one at a time and say so in comments (for example `HeldTaskOrderTests.cs:14-15`):

  | File | Line | Test |
  |---|---|---|
  | HeldTaskOrderTests | :12 | `A_held_task_still_held_by_a_second_full_limit_does_not_hold_up_a_task_behind_it` |
  | HeldTaskOrderTests | :54 | `Held_tasks_not_reached_once_the_max_running_tasks_is_reached_start_...` |
  | HeldTaskOrderTests | :108 | `A_limit_named_on_a_group_holds_back_...` (duplicate, see below) |
  | LimitUseTests | :12, :60, :92 | about the slots in use |
  | LimitUseTests | :131, :153 | read only the final snapshot |
  | MaxRunningTasksTests | :42 | `Whenever_a_task_settles_the_next_ready_task_in_declaration_order_starts` |
  | MaxRunningTasksTests | :82 | `A_task_that_has_just_become_ready_starts_before_a_held_task_later_in_declaration_order` |
  | MaxRunningTasksTests | :114 | duplicate, see below |
  | LimitTests | :102 | `A_task_holds_its_own_limits_and_those_of_every_group_that_holds_it` |
  | LimitTests | :209 | `A_ready_task_whose_limit_is_full_is_passed_over_and_a_task_behind_it_starts` |
  | GroupTests | :68 | `A_group_is_ready_while_every_task_beneath_it_is_held_ready_by_reaching_the_max_running_tasks` |
  | GracePeriodTests | :89 | `The_snapshot_carries_the_grace_period_and_the_deadline` (duplicate, see below) |

- 7 tests add a **sentinel task** to the graph under test only to learn that an upstream has settled:
  - `BlockingTests.cs:8` (sentinel `load-settled` at `:16`), `:78` (`:87`), `:137` (`:151`) and `:170` (`:179`);
  - `DependencyTests.cs:218` (`prepare-settled`, `:229`);
  - `FailureSummaryTests.cs:8` (`verify-settled`, `:22`) and `:42` (`:67`).
- Pool tests that stay on the pool on purpose, by their names or their class comment:
  - `GracePeriodTests.cs:156` and `:297` (`GracePeriodTests.cs:7-11` says two tests are about the real host);
  - `EndingEarlyTests.cs:305` and `:329` ("on the thread pool").

**Target structure**
- 12 pool tests and 7 sentinel tests become one `ScriptedRun` each, following the model of `MaxRunningTasksTests.cs:9` and `LimitTests.cs:9`:
  - `ScriptedRun.Start(graph, options)`, then `Pump()`;
  - assert on `run.Run.Current` or `body.Started.IsCompleted` between steps;
  - `Release()` a body, then `Pump()`;
  - `Finish(TimeSpan.Zero)`, then assert on `reporter.Lines` and the result.
- The sentinel tasks go. "The upstream has settled" becomes a point in the script, after `Pump()` following the failing body. The asserted `reporter.Lines` lose the sentinel's lines, for example `BlockingTests.cs:40-41`.
- The comments that justify releasing bodies in turn go, because the script states the order.
- The three duplicates (`HeldTaskOrderTests:108`, `MaxRunningTasksTests:114`, `GracePeriodTests:89`) are left as they are. T-7a deletes them, and rebinding them first would be wasted. Their removal is counted once, in T-7a.

**Steps**
1. For each listed test, swap `Runner.RunAsync` for `ScriptedRun.Start`. Swap each `await x.Started` for `Pump()` followed by an assert of `x.Started.IsCompleted`, and `await run` for `Finish(TimeSpan.Zero)`.
2. Keep every assertion's meaning. Where a test compared `IndexOf` positions in `reporter.Lines` (for example `HeldTaskOrderTests.cs:44-50`), it may now assert state at each step instead. It must still pin the same order.
3. For the sentinel tests, delete the sentinel task and its `PausedBody`. Read `run.Run.Current` after the pump that applies the upstream's settle, and drop the sentinel lines from the expected lists.
4. Leave `using Dagline.Testing;` in each file that newly needs it.

**What gets deleted:** 7 sentinel tasks and the comments about release order. No test is deleted.

**Coverage before → after:** the same 19 tests and the same claims, now each in one stated order. Survivors for the three duplicates are named in T-7a.

**Tests touched:** the 19 listed above.

**Depends on:** none. **Size:** one session.

---

### T-5 Journal and reporter tests stop leaving runs live without a script

**Track:** test. **Kind:** rebinding.

**Current structure**
- 14 unscripted live runs (`var run = Runner.RunAsync(...)` not awaited at once), whose assertions read state while the run is live:

  | Test (method line) | Run at | What it waits on and reads |
  |---|---|---|
  | `JournalDeletingTests.cs:26` `Deleting_a_journal_a_run_holds_is_refused` | :33 | |
  | `JournalHoldingTests.cs:8` `A_second_run_on_a_journal_a_paused_run_holds_throws_before_any_run_exists` | :16 | |
  | `JournalHoldingTests.cs:32` `The_options_are_checked_before_the_lock` | :40 | |
  | `JournalListingTests.cs:112` `A_journal_a_run_holds_is_listed_in_use` | :118 | |
  | `JournalListingTests.cs:132` `A_journal_cut_before_its_run_ended_is_listed_died_with_a_task_started_and_never_settled_as_running` | :140 | |
  | `JournalListingTests.cs:209` `A_listing_counts_no_earlier_successes_and_no_waiting_tasks` | :229 | |
  | `PlainTextJournalTests.cs:13` `The_second_run_of_the_reference_journal_prints_...` | :39 | advances a `FakeTimeProvider` at `:43` and `:46` with no pump |
  | `PlainTextReporterTests.cs:303` `A_duration_is_seconds_under_a_minute_...` | :313 | advances up to 26 h at `:315` with no pump, then filters out every `" tasks: "` line at `:319` because their number depends on timing |
  | `ReporterTests.cs:8` | :16 | `PausedReporter.Paused`, `RecordingReporter.Ended` |
  | `ReporterTests.cs:207` | :215 | same |
  | `ReporterTests.cs:244` | :252 | same |
  | `ReporterTests.cs:272` `The_events_still_queued_for_a_reporter_when_it_is_dropped_are_let_go` | :285 | a loop of up to 100 `GC.Collect` + `Task.Yield` (`:294-298`) |
  | `SnapshotTests.cs:30` | :38 | `reporter.Source`, `prepare.Started` |
  | `WaitingTests.cs:306` | :320 | same |

  The first six wait on `load.Started` or `holder.Source` and read a refusal, a listing or the state of the journal while it is held.
- `GracePeriodTests.cs:327` `A_body_let_go_that_ends_later_changes_nothing_and_raises_nothing` is already scripted. It subscribes to the process-wide `TaskScheduler.UnobservedTaskException` (`:330`) and calls `GC.Collect` (`:335-336`) with no `[NotInParallel]`. An unobserved exception from any other test running at that moment fails it.

**Target structure**
- Each of the 14 is one `ScriptedRun`: `Start`, `Pump()`, assert while the body is paused, `Release()`, `Pump()`, `Finish(TimeSpan.Zero)`.
- The `FakeTimeProvider` goes in the options, and the reporter's own clock is the same instance. It is advanced on the test thread only after a `Pump()`, so every timer the test means to fire is already set (CODING_STANDARDS "Time is faked").
- The reporter-held tests (`ReporterTests.cs:8, :207, :244`) script the hold:
  - pump until the watching reporter has every event;
  - assert that the held reporter has only "run started" and that `run.Run.Result.IsCompleted` is false;
  - `Release()`, `Pump()`, `Finish`.
  - They keep `PausedReporter` for now, and T-6 replaces it. If its asynchronous continuation does not come back to the pump under `ScriptedRun`, use `PumpUntil(..., limit)` once after `Release()` and note why.
- `ReporterTests.cs:272`:
  - Run in a non-inlined local function (`[MethodImpl(MethodImplOptions.NoInlining)]`) so that the test frame holds no event.
  - After `Finish`, make one `GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();` in place of the loop.
  - The loop's comment (`:291-292`) explains a thread on the pool that may still hold the last event. A scripted run has no such thread.
- `PlainTextReporterTests.cs:303`: once scripted, the number of `" tasks: "` lines is deterministic. Keep the filter only to focus on the duration wording, and add a comment that it no longer hides a race. Better still, assert the whole line list.
- `PlainTextJournalTests.cs:13` must still print exactly the block shown in `docs/articles/reporters.md:417-430` (the journal id aside).
- `GracePeriodTests.cs:327` gets `[NotInParallel]` with no key. Check that the TUnit version pinned in `Directory.Packages.props` runs keyless `[NotInParallel]` tests apart from every parallel test. If it does not, filter `unobserved` to the exceptions whose inner exception is the test's own `"the store went away"` instance. That is a cheaper fix that needs no serialisation, and it can be done as well.

**Steps**
1. Rebind the 14 as above, one file at a time.
2. Add the mark (and, if needed, the filter) to `GracePeriodTests.cs:327`.
3. Acceptance check by grep: `grep -nE '= Runner\.RunAsync\(' tests/Dagline.Tests` returns none of the 14. `GracePeriodTests.cs:156`, `:297` and `EndingEarlyTests.cs:305`, `:329` stay on the pool on purpose.

**What gets deleted:** the GC retry loop at `ReporterTests.cs:294-298`. After this item, nothing in these 14 awaits `RecordingReporter.Ended` or `PausedReporter.Paused`.

**Coverage before → after:** the same 15 tests and claims, with no unstated order.

**Out of scope, noted:**
- `JournalListingTests.cs:19` advances the clock inside a body during `Runner.RunAsync`.
- `ContinueTests.cs:182-192` asserts the exact event order of an unscripted run.
- `ConsoleStopTests` leaves 8 of 10 scripted runs unfinished (`:146-156`).

**Tests touched:** the 15 above.

**Depends on:** none. **Size:** one session.

---

### T-6 One set of test helpers

**Track:** test. **Kind:** consolidation.

**Current structure**

*Reporters that hold a call.* There are 7 variants of one idea:
- `PausedReporter` (TestSupport):
  - holds at the **first** event;
  - honours the token (`WaitAsync(cancellationToken)`, `:66`);
  - uses `RunContinuationsAsynchronously` (`:13-14`);
  - repeats `RecordingReporter`'s lock, events, snapshots and `Lines` verbatim (`PausedReporter.cs:10-47` against `RecordingReporter.cs:9-52`);
  - used only by `ReporterTests` (3 uses).
- `ReporterStopTests.cs:139` `HeldReporter(string holdsOn)`:
  - holds on a **named line**;
  - **ignores** the token, "as a stuck reporter would";
  - records tokens (`Tokens`);
  - its plain TCS resumes on the pump.
- `ReporterWaitTests.cs:384` `HeldReporter(string holdsOn)`: the same text as the above, plus `Throw(Exception)`.
- `RunLoopTests.cs:459` `HeldReporter`: holds at the first event, ignores the token, resumes on the pump.
- `DisplayRun.cs:173` `HeldReporter(inner, holdBefore)`:
  - a **decorator**: it holds before forwarding to the reporter under test;
  - it holds that event and every one after it;
  - it honours the token.
- `DrawingFailureTests.cs:131` `StuckBefore(stuckOn, inner)`: a decorator stuck until its token is cancelled (`Task.Delay(Timeout.Infinite, ct)`).
- `InstantClockRunTests.cs:135` `HeldUntilDroppedReporter` (Testing.Tests).

*Waiting bodies* (Spectre: 8 sites in 3 forms).
- Inline `BeginWaiting` plus a paused body at 6 sites: `AsciiTests.cs:33`, `HeaderTests.cs:16`, `SpaceTests.cs:114` and `:194`, `WidthTests.cs:23`, `WorkingAndWaitingTests.cs:34`.
- `GroupsTests.cs:243` `Waiting(PausedBody)`.
- `WorkingAndWaitingTests.cs:251` `WaitingBody(text, status)`, with `Begin`, `Release` and an optional status text.

*`Chain()`.* 4 private copies, each a different graph:
- `EndingEarlyTests.cs:343` `Chain(PausedBody prepare)`: prepare → load.
- `ReporterStopTests.cs:123` `Chain()`: prepare → publish.
- `ReporterWaitTests.cs:369` `Chain(PausedBody? prepare = null)`: prepare → load.
- `RunLoopTests.cs:378` `Chain()`: prepare → load (`Task.Yield`) → publish.
- `StepCoreEffectTests.cs:357` returns internal `BuiltTask`s for the step core. It is excluded, because it serves the sanctioned internal test.

*TestSupport helpers used by one project.* 9 of 16 are used only by Dagline.Tests: ConsolePresses, CountsByStatus, DiskHeavy, JournalCutter, JournalEntries, JournalFlushes, JournalHeader, PausedReporter and QuickJournal. Several cannot move:
- `ConsolePresses` and `JournalFlushes` are the only callers of internal hooks, through `InternalsVisibleTo Dagline.TestSupport` (`src/Dagline/Dagline.csproj:16`). `CODING_STANDARDS.md` (the two hook paragraphs) places them in TestSupport and says no test project reaches a hook directly.
- `JournalEntries` and `JournalHeader` use `JournalLine`, which is internal to TestSupport and "the only test code that knows the journal's line format". `JournalWriteFailure` uses it too, and Spectre uses `JournalWriteFailure`, so `JournalLine` stays.
- `QuickJournal` becomes used by two projects once T-3 converts Spectre.

*The transitive reference.* `Dagline.TestSupport.csproj` references `src/Dagline.Testing`, yet no TestSupport source uses it. Dagline.Tests (24 files) and Spectre.Tests (3 files) reach `ScriptedRun` only through that transitive edge. `Dagline.Tests.csproj:4-5` and `Dagline.Spectre.Tests.csproj:4-5` do not reference `Dagline.Testing`.

**Target structure**
- **One recording reporter with an optional hold**, in TestSupport: `RecordingReporter`.
  - Constructors: `new RecordingReporter()` (as today) and `RecordingReporter.HeldAt(string line, bool honoursToken = false)`. `HeldAt(EventLine of the first event)` covers `PausedReporter`.
  - Members: `Release()`, `Throw(Exception)` and `Tokens`.
  - The hold's TCS has no `RunContinuationsAsynchronously`, so the held call resumes on the pump that delivers to it under `ScriptedRun`. With `honoursToken: true`, it awaits `WaitAsync(token)`.
  - It replaces `PausedReporter` and the three Dagline.Tests `HeldReporter`s.
  - `Source` and `Ended` stay only if a caller remains after T-4 and T-5. Check with grep, and delete whichever has no caller.
- **One held decorator for Spectre**, private to `tests/Dagline.Spectre.Tests`: `HeldBefore(IReporter inner, string line)`.
  - With `Release()` it covers `DisplayRun.HeldReporter`.
  - With a mode that waits until the token is cancelled, it covers `StuckBefore`.
  - It stays a decorator, because these wrap the reporter under test and do not record.
  - `HandledLines` (`DisplayRun.cs:159`) has its own purpose and stays.
- `InstantClockRunTests.HeldUntilDroppedReporter` stays in Testing.Tests. Its subject is the reporter being dropped, not a hold.
- **One waiting body** in `tests/Dagline.Spectre.Tests` (only Spectre uses it): `WaitingBody(string text, string? status = null, bool beginsAtOnce = true)`, with `Body`, `Begin()` and `Release()`, on `PausedBody`. The 8 sites use it.
- **One graph helper** in `tests/Dagline.Tests`: `static Graph Chain(params TaskBody[] bodies)`, which builds `prepare`, `load` and `publish` from as many bodies as are given. Callers pass `PausedBody.Body`, `_ => Task.CompletedTask` or a yielding body. The 4 private copies call it. Where a test asserts the task names, it keeps the names it used. `ReporterStopTests` used prepare → publish; switch it to prepare → load and update its expected lines, or give `Chain` the names.
- **Helpers move to the one project that uses them:** `CountsByStatus`, `DiskHeavy` and `JournalCutter` move to `tests/Dagline.Tests`. `PausedReporter` is deleted. `ConsolePresses`, `JournalFlushes`, `JournalEntries`, `JournalHeader`, `JournalLine`, `JournalWriteFailure`, `QuickJournal`, `EventLine`, `PausedBody`, `StoppedBody`, `RecordingReporter` and `TemporaryDirectory` stay, each for the reason above.
- **References:**
  - `Dagline.Tests.csproj` and `Dagline.Spectre.Tests.csproj` add a `ProjectReference` to `src/Dagline.Testing/Dagline.Testing.csproj`.
  - `Dagline.TestSupport.csproj` drops its reference to it.
  - Remove the unused `using Dagline.TestSupport;` at `TaskHarnessContinueTests.cs:1` and `TaskHarnessStopTests.cs:2`.

**Steps**
1. Extend `RecordingReporter` with the hold. Port `ReporterTests` (from `PausedReporter`), `ReporterStopTests`, `ReporterWaitTests` and `RunLoopTests` to it, and delete the private classes and `PausedReporter.cs`.
2. Write `HeldBefore` in Spectre.Tests, and port `DisplayRun` and `DrawingFailureTests` to it.
3. Add `WaitingBody` to Spectre.Tests, and port the 8 sites.
4. Add `Chain(params TaskBody[])` to Dagline.Tests, and port the 4 copies.
5. Move the three helpers, fix their namespaces (or keep `Dagline.TestSupport` as the namespace, to keep the diff small), and fix the project references.

**What gets deleted:**
- `PausedReporter.cs`;
- 3 private `HeldReporter` classes (`ReporterStopTests.cs:139`, `ReporterWaitTests.cs:384`, `RunLoopTests.cs:459`);
- `DisplayRun.HeldReporter` and `StuckBefore`, folded into one decorator;
- `GroupsTests.Waiting` and `WorkingAndWaitingTests.WaitingBody`, which move to the shared one;
- 4 private `Chain` methods;
- the transitive `Dagline.Testing` reference.

**Coverage to hold**
- Every behaviour of the replaced helpers stays available:
  - hold at the first event, or at a named line;
  - ignore the token, or honour it;
  - resume on the pump;
  - `Throw`;
  - record tokens;
  - decorate the reporter under test;
  - stuck until cancelled.
- Every ported test keeps its assertions. Expected lines change only where `Chain`'s task names change.

**Flagged conflicts (not edited here, since a test item edits only test code)**
- `AGENTS.md` (Layout) still lists a "scripted driver" in `tests/Dagline.TestSupport`. It is `ScriptedRun` in `Dagline.Testing` now.
- `CODING_STANDARDS.md` "Shared support is not shipped" matches the moves. The hook paragraphs keep `ConsolePresses` and `JournalFlushes` in TestSupport, and this item keeps them there.

**Tests touched:** those in ReporterTests, ReporterStopTests, ReporterWaitTests, RunLoopTests, DisplayRun users and DrawingFailureTests, and the 8 waiting sites. All are mechanical.

**Depends on:**
- T-4 and T-5, so that the reporter waits they remove are gone.
- T-3, so that `QuickJournal` is known to be shared before deciding what moves.

**Size:** one session.

---

### T-7 Structure-coupled tests rebound and duplicates removed

The item is split in two because it touches about 45 tests in about 30 files. **T-7a** is Dagline.Tests: 8 rebinds and 27 removals. **T-7b** is Spectre and Testing: 7 rebinds and 7 removals.

For every removal, the rule is the same. Before deleting a test, check that each member it asserts is asserted by its survivor. Where one is not, move that assertion line, or that `[Arguments]` case, onto the survivor.

#### T-7a Dagline.Tests

**Track:** test. **Kind:** rebinding and consolidation.

**Rebinds (8)**

| Test | Coupled to | Target |
|---|---|---|
| `RunLoopTests.cs:70` `The_loop_reads_the_clock_once_for_each_input_...` | `clock.Reads.ShouldBe(5)` at `:79`, a call count on the private `CountingClock` | Delete the count line. Keep the per-event times (`:81-87`), which show "the events of one step share its time". |
| `RunLoopTests.cs:91` `The_message_detail_lines_and_a_reported_failure_leave_the_clock_alone_...` | `clock.Reads` deltas (`:118-134`) | Rebind to event times. On a `FakeTimeProvider` with `AutoAdvanceAmount = 1s`, every read moves the clock, so a report that read it would shift every later event's time. Assert the times of the events after a message, detail lines and a fail (unshifted) and after a warning and a wait (shifted). Fold in `RunTimeTests:55`'s progress case. |
| `RunTimeTests.cs:55` `A_report_that_is_never_an_event_does_not_read_the_clock` | `AutoAdvanceAmount` read count (`:58`) | Merged into `RunLoopTests:91` above, then deleted (counted below). |
| `CheckpointSaveTests.cs:197` `A_fault_in_the_loop_answers_the_save_...` | `BreakingClock` with `FailAtRead = 2` (`:199`, `:277-278`), which depends on how often the loop reads the clock | A clock that throws once the test sets `clock.Broken = true`. The script sets it after the save is posted and before the `PumpLoop()` that takes it. |
| `ProgressTests.cs:162` `Progress_leaves_every_group_above_its_task_as_it_was` | `ShouldBeSameAs` at `:182-183` | Delete the two identity lines. Assert the groups' `StatusText`, `Count` and `Counts` values are unchanged. Run it as a `ScriptedRun` while at it, since it is a live pool run reading `source.Current`. |
| `TaskCountsTests.cs:358` `A_group_keeps_one_counts_value_while_its_counts_are_unchanged_...` | `Counts` reference identity (`:382-384`), promised only by the internal comment at `src/Dagline/RollUp.cs:121` | Value equality: `Counts.ByStatus()` before equals after one and two warnings, and differs at the end. Rename it to `A_warning_leaves_a_groups_counts_unchanged_and_a_settle_changes_them`. |
| `TaskReportTests.cs:430` `A_group_keeps_its_counts_value_while_only_warnings_beneath_it_change` | the same identity (`:449-450`), and the same claim as the test above | Deleted as a duplicate of the rebound `TaskCountsTests:358` (counted below). |
| `PackageTests.cs:23` `A_closed_abstract_type_has_an_abstract_member_that_code_outside_Dagline_cannot_override` | reflection with `BindingFlags.NonPublic` (`:25-27`) | There is no public observation of "outside code cannot derive". If adding `Microsoft.CodeAnalysis.CSharp` to `Directory.Packages.props` for tests is acceptable, compile a snippet deriving from `RunEvent`, `Journal` and `Node` against `Dagline.dll` and assert error CS0534. Otherwise keep the test and add a `//` reason that it is the one reflection test, and why. Do not add a seam. |

**Removals (27): removed → survivor**
1. `RunTests.cs:8` `A_chain_of_tasks_runs_in_order_and_the_run_is_complete` → `RunLoopTests.cs:153` (scripted lines equal the pool's events and snapshots).
2. `RunLoopTests.cs:141` `The_same_chain_runs_to_complete_on_the_thread_pool` → `RunLoopTests.cs:153`.
3. `EndingEarlyTests.cs:77` `A_drain_before_a_body_s_end_starts_nothing_more_and_tells_no_task` → `DrainTests.cs:13`.
4. `DrainTests.cs:64` `A_drain_in_which_every_running_task_succeeds_and_nothing_is_left_is_complete` → `EndingEarlyTests.cs:106`.
5. `GracePeriodTests.cs:89` `The_snapshot_carries_the_grace_period_and_the_deadline` → `EndingEarlyTests.cs:16`, `:173` and `:213` (the same `Stop` facts and deadline, scripted). This is one of T-4's 15.
6. `RunTests.cs:186` `Options_that_do_not_fit_the_graph_throw_at_the_start_before_any_task_starts` → `RunConfigurationTests.cs:71` and `:8` (the body never ran).
7. `MaxRunningTasksTests.cs:114` `With_a_max_running_tasks_of_one_...` → `MaxRunningTasksTests.cs:9`. One of T-4's 15.
8. `HeldTaskOrderTests.cs:108` `A_limit_named_on_a_group_holds_back_...` (2 cases) → `LimitTests.cs:50` together with `LimitTests.cs:102`. One of T-4's 15.
9. `RunTests.cs:65` `Tasks_with_no_dependency_between_them_all_become_ready_then_start_in_declaration_order` → `GraphTests.cs:8` (`:22-31`) and `StepOrderTests.cs:8`.
10. `NodePathTests.cs:25` `Parent_is_the_path_without_its_last_segment_and_null_at_the_root` → `NodePathTests.cs:108`.
11. `NodePathTests.cs:141` `The_path_of_a_task_at_the_root_is_its_segment` → `NodePathTests.cs:121`.
12. `NodePathTests.cs:13` `A_segment_may_use_letters_digits_dot_underscore_and_hyphen` → `NodePathTests.cs:63`.
13. `FailedJournalWriteTests.cs:150` `A_run_end_that_cannot_be_written_...` → `FailedJournalWriteTests.cs:370` (scripted).
14. `CheckpointTests.cs:301` `A_save_made_during_the_grace_period_succeeds_...` → `CheckpointSaveTests.cs:89`.
15. `CheckpointTests.cs:336` `A_save_or_clearing_after_the_run_has_let_go_of_the_task_throws_...` → `CheckpointSaveTests.cs:135`. Check that the "or clearing" half is asserted there. If it is not, move it.
16. `JournalDeletingTests.cs:90` `Deleting_an_id_not_in_the_id_format_is_an_argument_error` (3 cases) → `JournalDeletingTests.cs:80`, made `[Arguments]` over the same three ids (`../…`, uppercase, empty). Only `:80` asserts that the throw is synchronous.
17. `SnapshotAnswerTests.cs:142` `A_run_with_no_journal_has_no_earlier_successes` → `ContinueTests.cs:348`. Add `result.Snapshot.EarlierSuccesses.ShouldBeEmpty()` there, since `:348` asserts the count but not the query list.
18. `TaskCountsTests.cs:9` `A_continuing_run_counts_its_earlier_successes_...` → `ContinueTests.cs:201`.
19. `TaskCountsTests.cs:322` `A_warning_beyond_the_number_kept_is_counted_in_a_group_two_levels_above_...` → `TaskCountsTests.cs:281`. Check that "publishes nothing" is asserted there; move the line if not.
20. `TaskCountsTests.cs:179` `A_group_says_how_many_tasks_beneath_it_wait_...` → `TaskReportTests.cs:388`.
21. `WaitingTests.cs:93` `Overlapping_scopes_make_one_wait_...` → `TaskReportTests.cs:46`.
22. `WaitingTests.cs:144` `Disposing_a_scope_twice_closes_it_once` → `TaskReportTests.cs:46`.
23. `WaitingTests.cs:269` `A_task_that_settles_with_a_scope_open_ends_its_wait_...` → `TaskReportTests.cs:83`.
24. `WaitingTests.cs:173` `A_waiting_task_is_running_and_its_group_and_the_run_are_...` → `TaskReportTests.cs:320`.
25. `WaitingTests.cs:205` `Progress_set_while_waiting_is_in_the_snapshot` → `WaitUntilAsyncTests.cs:12`, with `:41` showing the helper and a hand-written scope are marked the same.
26. `TaskReportTests.cs:430` → `TaskCountsTests.cs:358` (rebound above).
27. `RunTimeTests.cs:55` → `RunLoopTests.cs:91` (rebound above).

After this, `HeldTaskOrderTests` keeps 2 tests, `RunTimeTests` 1 and `WaitingTests` 5. `WaitingTests.cs` also has stray double blank lines (for example `:9-10`, `:53-54`) and a `_runStart` field between tests (`:232`). Tidy them while there.

**Steps:** do the rebinds first, then the removals in list order, moving the assertions the rule above calls for.

**What gets deleted:** 27 tests, `RunLoopTests.CountingClock` (`:431`) if nothing else uses it, and `CheckpointSaveTests.BreakingClock`'s read counter.

**Coverage to hold:**
- Every claim above has its named survivor.
- The ADR 0015 amendment "the loop reads the clock once per timed input, not for message, detail lines or a reported failure" stays pinned, by event times in place of read counts.

**Tests touched:** the 8 rebinds, and the survivors that gain a line or a case: `ContinueTests:348`, `JournalDeletingTests:80`, and possibly `CheckpointSaveTests:135` and `TaskCountsTests:281`.

**Depends on:** T-4 (it leaves items 5, 7 and 8 for this item). Run it after T-6 as well, to avoid conflicts in the files whose reporters T-6 replaces. **Size:** one session.

#### T-7b Spectre and Testing

**Track:** test. **Kind:** rebinding and consolidation.

**Rebinds (7)**

| Test | Coupled to | Target |
|---|---|---|
| `GroupsTests.cs:8` `There_is_a_row_per_group_two_levels_down_...` | whole frame at `:36` (header, Working and Problems panes too) | `frame.Skip(3).Take(n)`: the group rows only, as `GroupsTests.cs:104` already does. |
| `ProblemsTests.cs:8` `Failures_are_listed_newest_first_with_what_each_blocks_...` | whole frame at `:31` | `Problems(frame)` (`ProblemsTests.cs:234`). |
| `ProblemsTests.cs:143` `The_latest_three_warnings_are_chosen_by_the_order_their_events_came` | whole frame at `:167` | `Problems(frame)`. |
| `StopBannerTests.cs:8` `After_a_stop_a_banner_under_the_header_counts_down_the_grace_period` | whole frame at `:33` | Lines 0-3 only: the header and the banner's place under it. Lines 4-10 (groups, working) go. |
| `WorkingAndWaitingTests.cs:8` `The_working_and_waiting_panes_show_what_the_run_is_doing_now` | whole frame at `:53` | The Working and Waiting panes, by `SkipWhile` over the `"── Working"` title, as `:93` does. The full frame is the docs example at `docs/articles/terminal-ui.md:68-94`, but no test links the two. Drop the header and group lines. |
| `TaskHarnessTests.cs:189` `The_run_is_on_a_new_journal_in_a_temporary_directory_that_disposal_deletes` | scans the system temp directory for the core's journal file name `yyyyMMdd'T'HHmmss'Z'-*.journal` (`:244-248`) | Enumerate only `dagline-harness-*` directories under `Path.GetTempPath()`, the prefix that `docs/articles/testing-your-tasks.md:59` documents. Find the one whose `Journals.ListAsync` lists a journal with `Created` equal to the unique start (`:241`). That uses the public listing, not the file-name format. The rest of the test (parent directory, prefix, Unix mode, disposal deletes) stays. |
| `TaskHarnessStopTests.cs:404` `With_no_clock_passed_the_run_is_on_a_clock_that_is_not_public_and_...` | reflection: `seen.GetType().IsVisible.ShouldBeFalse()` (`:421`) | Delete `:421`. Keep `ShouldNotBeOfType<InstantClock>()` (`:420`), and keep the behaviour, which is the documented promise: `checks.ShouldBe(1)` and no delay ending while the task waits. Rename it to drop "not public". |

After the rebinds, the three `Pinned`/`Rule` copies (`ProblemsTests.cs:238/:241`, `SpaceTests.cs:153/:155` fixed at width 80, `StopBannerTests.cs:127`) may fold into one helper in Spectre.Tests. `WorkingAndWaitingTests.cs:211` `Row` is the same as `Pinned` at width 80. The fold is optional. It cuts the number of places that encode how a pane title rule is drawn.

**Removals (7): removed → survivor**
1. `SpaceTests.cs:53` `At_30_rows_the_frame_has_every_pane_cut_to_its_share` → `SpaceTests.cs:15`, case `[Arguments(30, 9, 7, 6)]`. The exact row text it adds is covered per pane by `WorkingAndWaitingTests.cs:121`, `:154` and `ProblemsTests.cs:8`.
2. `ScriptedRunTests.cs:88` `An_export_that_ends_before_the_stop_lets_the_report_start` → `ScriptedRunTests.cs:50`. It is the docs example at `docs/articles/testing-your-tasks.md:271-290`, so the example is then pinned only in substance by `:50`.
3. `TaskHarnessStopTests.cs:425` `A_clock_passed_in_is_used_as_is` → `TaskHarnessTests.cs:145` `A_clock_passed_in_is_the_one_the_body_sees`.
4. `TaskHarnessStopTests.cs:477` `A_second_run_hands_back_the_checkpoint_saved_before_the_stop` → `TaskHarnessContinueTests.cs:176` (stopped at its wait, the next run re-attaches with the checkpoint). The sample's `BatchTasksTests.cs:538` is a deliberate overlap and is kept.
5. `TaskHarnessContinueTests.cs:8` `A_second_run_hands_the_task_the_checkpoint_it_saved_before_failing` → `TaskHarnessContinueTests.cs:25`. Its "a" then "aa" outcome proves the second run saw the first run's checkpoint.
6. `TaskHarnessStopTests.cs:26` `With_no_clock_passed_a_delay_before_the_wait_ends_at_once_...` → `TaskHarnessStopTests.cs:105` (the same body shape, plus the clock and the check count).
7. `TaskHarnessStopTests.cs:140` `With_no_clock_passed_a_seeded_body_that_delays_before_its_wait_...` → `TaskHarnessStopTests.cs:105`. The seeding is covered by `TaskHarnessContinueTests.cs:80`.

**What gets deleted:** 7 tests, and the whole-frame expectations in 5 tests.

**Coverage to hold:**
- Each rule stays asserted by the test that names it.
- The header and group rules stay owned by `HeaderTests` and `GroupsTests`.

**Tests touched:** the 7 rebinds.

**Depends on:** T-6 (the shared Spectre helpers), as a soft dependency. **Size:** one session.

---

### T-8 Fill the display and testing-package intent gaps

**Track:** test. **Kind:** characterization.

**Current structure (gaps, verified by grep and reading)**

*Spectre* (`tests/Dagline.Spectre.Tests`):
1. The STOPPING banner's journal variant has no test. `src/Dagline.Spectre/StopBanner.cs:48-50` adds "the journal could not be written" when `stop.By is StopRequester.Dagline`. `SummaryTests.cs:89` and `:109` test only the summary after a failed write.
2. No banner below 60×15. `SmallTerminalTests.cs:10` (`Below_60_columns_or_15_rows_the_frame_is_the_header_alone`, cases 59×24 and 80×14) has no drain or stop. `Frame.cs:12,15` sets the least width to 60 and the least height to 15.
3. The Problems-pane cut wording for cancelled tasks and warnings: `"and 1 more cancelled task, 2 more warnings"` (`ProblemsPane.cs:10-11`, `:55`, `:59-61`). Only the failures form is tested (`SpaceTests.cs:47`).
4. Durations in hours: `DisplayText.Duration` (`DisplayText.cs:45-59`) gives `"1h 15m"` at an hour or more. There is no test.
5. A resize to a larger terminal: only a shrink is tested (`DrawingTests.cs:74`, 80×24 to 40×2).
6. Two names promise more than their tests assert:
   - `GroupsTests.cs:233` `A_graph_with_no_nodes_draws_the_header_alone` asserts only `Frames >= 1` and "Run complete" (`:238-240`).
   - `WorkingAndWaitingTests.cs:232` `The_waiting_pane_is_not_shown_when_no_task_is_waiting_and_the_working_pane_not_when_none_is_running` never looks at a frame with nothing running.

*Dagline.Testing* (`tests/Dagline.Testing.Tests`):

7. The harness's own clock takes the later of two concurrent delays, not their sum (`docs/articles/testing-your-tasks.md:67`). There is no test. `InstantClock`, which adds them, is tested at `InstantClockTests.cs:179`.
8. `ScriptedRun.PumpUntil` and `PumpUntilAsync` return `false` when the limit runs out. Every call in `ScriptedRunTests.cs` (`:210`, `:382`, `:396`, `:413`) asserts `true`.
9. Planted checkpoints:
   - `docs/articles/testing-your-tasks.md:143` says that a planted checkpoint publishes no event and that a `null` or empty one plants none.
   - The harness exposes no reporter, so "publishes no event" cannot be observed through its public API. It stays covered for any save by `CheckpointTests.cs:386` (`A_checkpoint_is_in_no_event_and_no_snapshot`).
   - "An empty seed plants none" can be observed only as the body seeing `""` and the outcome's `Checkpoint` being `""`. That is the same as an empty save, which `CheckpointTests.cs:190` shows writes nothing.
10. `TaskOutcome.StatusText` is null once cleared and keeps line breaks. `WaitingText` is on one line, and null when the wait gave no text. These are documented (doc lines 37, 39). `TaskHarnessTests.cs:105`, `:120` and `:131` cover only the set and the never-set cases.

**Target structure (new tests)**
- Spectre:
  - `StopBannerTests`: `A_stop_Dagline_asked_for_after_a_journal_write_failed_says_the_journal_could_not_be_written`. Use `JournalWriteFailure.SettleOf("a").In(QuickJournal.New(dir))`, with a second task still paused, and assert banner line `frame[3]`.
  - `SmallTerminalTests`: `Below_60_columns_or_15_rows_a_stop_draws_no_banner`. Use 59×24 and 80×14, then a stop, and assert the frame is the header alone, with no "STOPPING".
  - `ProblemsTests`: `When_cancelled_tasks_and_warnings_do_not_fit_the_pane_says_how_many_of_each_it_left_out`, asserting the last line `"  and N more cancelled task(s), M more warning(s)"`.
  - `WorkingAndWaitingTests`: `A_time_running_of_an_hour_or_more_is_shown_in_hours_and_minutes`. Advance `display.Clock` by 1 h 15 m after a pump, and assert the `"1h 15m"` row.
  - `DrawingTests`: `A_console_resized_larger_gets_a_frame_at_the_new_size`, going 80×24 → 40×10 → 120×30. Assert the width and height of the last frame and `Overflowed` false.
- Testing:
  - `TaskHarnessTests`: `With_no_clock_passed_two_delays_in_flight_move_the_clock_to_the_later_of_the_two`. The body awaits `Task.WhenAll(Task.Delay(1 min, tp), Task.Delay(2 min, tp))` and asserts 2 min elapsed.
  - `ScriptedRunTests`: `Pumping_until_a_condition_that_never_holds_returns_false_once_the_limit_runs_out`, with `PumpUntil(_ => false, TimeSpan.Zero)`. Add a matching `PumpUntilAsync` test. A zero limit keeps it free of real-time waits.
  - `TaskHarnessContinueTests`: `A_null_or_empty_seed_plants_no_checkpoint`, with `[Arguments(null)]` and `[Arguments("")]`. The body sees `""` and `outcome.Checkpoint` is `""`.
  - `TaskHarnessTests`: `Status_text_set_to_null_is_none_in_the_outcome_and_line_breaks_are_kept`.
  - `TaskHarnessTests`: `Waiting_text_is_on_one_line_and_is_none_when_the_wait_gave_no_text`.
- Name fixes:
  - `GroupsTests.cs:233`: assert the last frame is the header alone. The frame has 3 lines and none starts with `"── "`. This also shows that no working pane is drawn when nothing runs.
  - `WorkingAndWaitingTests.cs:232`: a live run with nothing running is not reachable through a scripted run, because a ready task that fits always starts. Rename it to `The_waiting_pane_is_not_shown_when_no_task_is_waiting`. The "no working pane" half is now the `GroupsTests.cs:233` assertion.

**Steps:** add the tests above. Use `DisplayRun` (and, after T-6, the shared `WaitingBody`) for the Spectre ones and `TaskHarness`/`ScriptedRun` for the Testing ones. No real-time waits.

**What gets deleted:** nothing.

**Coverage before → after:** gaps 1-8 and 10 are covered. Gap 9 is covered for what is observable.

**What stays untestable (say so in the PR)**
- Auto choosing the display on a real ANSI terminal. `src/Dagline.Spectre/AutoReporter.cs:40` reads the static `Console.IsOutputRedirected`. Under a test runner that redirects output, `ChoosingTests.cs:47` and `:64` give plain text whatever `Ansi` is, so they would not catch the ANSI check being removed.
- ADR 0012 rule 2 and its consequences: the cursor left below the last frame, frames drawn when the alternate screen is ignored, and stray output overwritten. The `Screen` emulator cannot model these.
- That a planted checkpoint publishes no event, through the harness.

**Tests touched:** `GroupsTests.cs:233` (one assertion added) and `WorkingAndWaitingTests.cs:232` (renamed).

**Depends on:** T-6 (the shared waiting body), as a soft dependency. C-5 depends on this item, because the journal-variant banner test pins what C-5 rebuilds. **Size:** one session.

---

### Track summary

| Item | Kind | Expected test-count change | Depends on |
|---|---|---|---|
| T-1 | characterization | Dagline.Tests +10 (5 fixtures × listing + continuation) | none |
| T-2 | characterization | Dagline.Tests +2 | none |
| T-3 | consolidation | 0 | T-1, T-2 |
| T-4 | rebinding | 0 (19 rebound; its 3 duplicates are removed in T-7a) | none |
| T-5 | rebinding | 0 (15 rebound or marked) | none |
| T-6 | consolidation | 0 | T-4, T-5 (and T-3) |
| T-7a | rebinding + consolidation | Dagline.Tests −27 | T-4 (after T-6) |
| T-7b | rebinding + consolidation | Spectre −1, Testing −6 | T-6 (soft) |
| T-8 | characterization | Spectre +5, Testing +6 | T-6 (soft) |

Per project, before → after: Dagline.Tests 498 → 483 (+10 +2 −27). Spectre 67 → 71 (−1 +5). Testing 86 → 86 (−6 +6). The sample stays at 4. **Total 655 → 644.** The figures for T-1 and T-8 are the planned tests. A fixture that combines shapes in T-1 lowers its +10.

## 9. Code convergence plan

The code track runs after the test track, protected by the consolidated suite. Concept unification comes first (C-2 to C-4), then the reporters' shared answers and the read model (C-5, C-6), then stopping and residue (C-7 to C-9). C-1 can run as soon as T-1 lands. Every item is written to be filed as an issue unchanged. A parenthetical such as "(08b)" or "(04-s2)" names the working-notes file behind a claim. It is provenance, in `architecture-review-2026-11-29-notes/`, and every item states its evidence inline.

Snapshot: a checkout of `main` (main at e400198). I read every production line cited below, plus
`StepCoreEffectTests.cs` and `SlotTryTests.cs` in full. Nothing was built. Each item can be lifted out as one GitHub issue.

Every item here is a code item. It changes `src/` and `docs/` only, and runs against the test suite as the test track
(T-1 to T-8) leaves it. "StepCore surface" means the shapes the two direct-drive test files bind to. Both files bind only to these:

- the four-argument `StepCore` constructor and `RunSettings.From(graph, options)`;
- `Apply`, `SnapshotAfter`, `TakeSnapshot`, `Samples` and `SlotTries`;
- the `Input` factories: `Start`, `Written`, `BodyEnded`, `WarningKept`, `MessageSet`, `WaitOpened`, `WaitClosed`,
  `DetailKept(task, string[])`, `FailureReported(task, string, string[])`, `CountsBeyondKeptChanged` and `Stop`;
- `TaskOutcome.Succeeded` and `TaskOutcome.UnexpectedFailure`;
- the `Effect` members `Kind`, `Event`, `Change`, `Task`, `Entries` and `Flush`. They never use an `Effect.` factory, `Save`, `Refusal` or `JournalError`;
- `TaskSample.Kept`, `TaskSample.KeepWarning(out bool)` and `TaskSample.KeepDetail(int, out bool)`;
- the positional constructors `HeaderEntry(...)` and `TaskSettledEntry(...)`.

They bind to no `TaskInstance` member. [verified]

---

### C-1 The journal's names are pinned in code

**Decided:** option (b) below. `[JsonIgnore]` is done as its own bug fix before T-1, so this item starts with the field gone.

**Premise check (step 0).** `RunEndedEntry.IsOneARunRecords` (`src/Dagline/JournalEntry.cs:121`) is a public
get-only property with no `[JsonIgnore]`. It was added in e400198, the commit the snapshot is on, and is unreleased: v0.1.0 is the
only tag, and the checked-in fixture's `runEnded` line does not have it. System.Text.Json writes public get-only properties, so
every `runEnded` line the current release writes very likely ends with `"isOneARunRecords":true` [inferred: no generated source
or journal written by e400198 exists in the worktree to confirm it]. Confirm this first by reading one `runEnded` line from a
journal a T-1 fixture run wrote. If the member is written, the maintainer must choose one of two options:

- (a) Pin it as `isOneARunRecords`. No byte changes, but a derived value stays in the format.
- (b) Mark it `[JsonIgnore]`. This restores the 0.1.0 line shape, and the current unreleased bytes change for that one member.

"No byte of any journal changes" holds only under (a). Under (b) it holds for every other member.

- **Track:** code. **Kind:** structure-only.
- **Current structure** [verified]:
  - Property names are derived from the C# parameter names of the eight entry records (`JournalEntry.cs:41-133`) by
    `PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase` (`src/Dagline/JournalJson.cs:14`).
  - Enum values are stored as the names of public C# members (`UseStringEnumConverter = true`, `JournalJson.cs:15`): `NodeStatus`
    (`"Succeeded"`, `"Failed"`, `"Blocked"`, `"Cancelled"`), `FailureKind` (`"Reported"`, `"Unexpected"`) and `RunOutcome`
    (`"Complete"`, `"Incomplete"`, `"Stopped"`; `"Unrecorded"` is read only to be refused, `JournalFile.cs:379`).
  - Only the 8 discriminators (`JournalEntry.cs:25-33`) are explicit.
  - So renaming a record parameter or a public enum member silently changes the file (04-s5 notes; 05b "Run outcome" row).
  - The parameter `RunStartedEntry.Cap` (`JournalEntry.cs:47,55`) uses an _Avoid_ term that is frozen into the format.
- **Target structure:**
  - Every positional parameter of the entry records gets `[property: JsonPropertyName("…")]` with today's camelCase text:
    `version`, `id`, `created`, `description`, `time`, `user`, `machine`, `cap`, `limits`, `pathsNotInGraph`,
    `pathsNotInGraphUnsucceeded`, `path`, `status`, `detail`, `detailOmitted`, `warnings`, `warningsOmitted`, `message`, `failure`,
    `blockedBy`, `outcome` and `text`.
  - In `JournalJson.cs`, an internal `JournalEnumConverter<TEnum>` (sealed) with three closed subclasses, `NodeStatusNames`,
    `FailureKindNames` and `RunOutcomeNames`. Each has a value-to-name map: today's spellings, for every member of the enum.
  - Register the three through `[JsonSourceGenerationOptions(Converters = [...])]` and drop `UseStringEnumConverter`: these are
    the only enums in the entries. Both the registration and the fallback below are [inferred]; confirm each at the first build.
  - Writing: the pinned name. A value with no pinned name is a fault in Dagline.
  - Reading: the pinned name first, then the same reading the built-in converter does today. Fall back to an inner
    `JsonStringEnumConverter<TEnum>` (AOT-safe), so numbers, and any case or numeric-string forms it accepts today [inferred],
    read exactly as now.
  - `"Unrecorded"` and the number `99` must still come back as `RunOutcome` values that `IsOneARunRecords` refuses
    (`JournalListingTests.cs:357`).
  - Not in scope: renaming the C# parameter `Cap`, an _Avoid_ term. Once names are pinned, that rename is possible without touching
    the file, but the spec does not ask for it.
- **Steps:**
  1. Settle the premise check above.
  2. Add the property-name attributes to `JournalEntry.cs`.
  3. Add the converter and the three maps to `JournalJson.cs`. Update the class remarks: names are pinned here and on the records,
     never derived.
  4. Update the `JournalEntry` remarks (`:9-20`): a new member gets an explicit name, and a C# rename never changes the file.
     At the first build, confirm that the generated context uses the three converters and that the fallback reads a number.
  5. No `docs/` change is needed: `compatibility.md:36-46` already promises the format, not its derivation.
- **What gets deleted:** `UseStringEnumConverter = true`. The camelCase policy can stay, but no longer decides any name.
- **Tests that prove intent is preserved:**
  - `JournalCompatibilityTests` (2 tests today) and the fixtures T-1 adds, which cover all 8 entry kinds, every status,
    failure kind and outcome, a died run, a torn last line and several runs;
  - `JournalListingTests`: `A_journal_whose_end_entry_gives_an_outcome_no_run_records_is_listed_unreadable_and_cannot_be_continued`
    (`"Unrecorded"` and `99`), `A_journal_with_several_runs_is_listed_by_its_latest_run_and_the_last_status_of_each_path`;
  - `KilledProcessTests.Every_cut_of_a_real_journal_continues_with_exactly_the_successes_and_checkpoints_whose_entries_were_whole`;
  - `ContinueTests.A_task_that_succeeded_is_an_earlier_success_with_its_whole_outcome_and_does_not_run`.
- **StepCore surface:** none. Attributes only: the positional `HeaderEntry` and `TaskSettledEntry` constructors that
  `StepCoreEffectTests` calls (`:40,115,423`) keep their parameters. Runs against unchanged tests.
- **Tests touched:** none.
- **Depends on:** T-1.
- **Size:** one session, small.

---

### C-2 One rule for kept lines

- **Track:** code. **Kind:** structure-only.
- **Current structure** [verified]. The rule "keep the first `TaskSample.Kept` (100), count the rest" is written four times:
  - Task side, for warnings: `TaskSample.KeepWarning` (`Loop/TaskSample.cs:78-98`).
  - Task side, for detail: `TaskSample.KeepDetail` (`:106-126`). The fields are `_warningsKept`, `_detailKept`,
    `_warningsBeyondKept` and `_detailBeyondKept` (`:31-34`). `LoopTaskRun.Warn` (`Loop/LoopTaskRun.cs:31-39`) and
    `LoopTaskRun.KeptLines` (`:97-102`, called at `:50` and `:65`) split the text into lines and cut them to what the sample keeps.
  - Loop side, when lines are added: `TaskInstance.AddDetailLines` (`TaskInstance.cs:390-397`) splits the lines again and caps
    them again with `TaskSample.Kept - _detail.Count`. Task-posted lines are already split and cut; an unexpected failure's
    lines (type, stack trace) are not.
  - Loop side, when counts are taken: `TaskInstance.TakeCountsBeyondKept` (`:189-208`) has two near-identical blocks gated on
    `Count >= TaskSample.Kept` (`:193`, `:200`). The lists and counts are held as four separate fields (`:34-39`).
  - `NodeSnapshot` has the pairs `Detail`/`DetailOmitted` and `Warnings`/`WarningsOmitted`. `TaskSettledEntry` has the same
    pairs. 08b, Change 1: "A kept/omitted cap ×3 files".
- **Target structure:**
  - An internal `readonly record struct KeptLines(IReadOnlyList<string> Lines, int Omitted)` in `src/Dagline/KeptLines.cs`, in the
    read model, with these members:
    - `const int Kept = 100`, which becomes the constant's home;
    - `static KeptLines None`;
    - `int Count` (lines plus omitted);
    - `bool IsFull` (`Lines.Count >= Kept`);
    - `static int HowManyFit(int keptSoFar, int adding)`;
    - `KeptLines With(IReadOnlyList<string> lines)` (adds lines that are already split, up to the cap, and counts the rest);
    - `KeptLines WithMoreOmitted(int more)`.
  - `TaskSample.KeepWarning` and `KeepDetail` keep their signatures and call `KeptLines.HowManyFit`. `TaskSample.Kept` stays, as
    `public const int Kept = KeptLines.Kept;`, because tests bind to it.
  - `KeptLines` names nothing under `Loop/`. After C-3, `NodeSnapshot` holds an `Outcome`, which holds `KeptLines`; if `KeptLines`
    read `TaskSample`, that chain would break C-6's rule.
  - `TaskInstance` holds `KeptLines _detail` and `KeptLines _warnings`. `TakeCountsBeyondKept` runs one private helper twice.
  - Text is split into lines once. `LoopTaskRun.KeptLines` splits a task's report. `TaskOutcome.UnexpectedFailure` produces
    `AddedDetail` already split: `[type, .. LineBreaks.Lines(trace)]`. `TaskInstance` never calls `LineBreaks.Lines`.
  - `Input.DetailKept(task, string[])` and `Input.FailureReported(task, string, string[])` keep their signatures.
- **Steps:**
  1. Add `KeptLines`.
  2. Rename the private method `LoopTaskRun.KeptLines` (`:97-102`) to `LinesToPost`, so it does not shadow the type.
  3. Rewrite the two `TaskSample.Keep*` bodies on it.
  4. Change the fields of `TaskInstance` (`:34-39`), `EarlierSuccess` (`:61-71`), `ToNodeSnapshot` (`:80-96`, which maps to the
     public pairs), `Warn`, `AddDetailLines` and `TakeCountsBeyondKept`.
  5. Split the stack trace in `TaskOutcome.UnexpectedFailure` (`TaskOutcome.cs:52-63`).
  6. Do not change `NodeSnapshot`'s public pairs or `TaskSettledEntry`.
- **What gets deleted:** the second split and the second cap in `TaskInstance.AddDetailLines`, one of the two
  `TakeCountsBeyondKept` blocks, and four `TaskInstance` fields.
- **Tests that prove intent is preserved:**
  - `WarningTests.Only_the_first_hundred_warnings_of_a_task_are_kept_and_published_and_the_rest_are_counted` and
    `A_warning_beyond_the_kept_shows_as_omitted_in_the_current_snapshot_with_nothing_else_reported_and_agrees_with_its_group`;
  - `MessageAndDetailTests.Only_the_first_hundred_detail_lines_of_a_task_are_kept_and_the_rest_are_counted_apart_from_its_warnings`
    and `Each_line_break_in_a_message_is_replaced_by_a_space_and_text_given_as_detail_is_split_into_one_line_per_break`;
  - `FailureTests.The_type_and_stack_trace_of_an_unexpected_failure_count_towards_the_hundred_detail_lines_kept` and
    `An_unexpected_failure_replaces_the_message_and_adds_its_type_and_stack_trace_after_the_detail_lines_already_set`;
  - `TaskReportTests.A_count_beyond_the_kept_shows_only_once_the_kept_are_applied_and_a_tasks_warning_count_and_its_groups_always_agree`;
  - `TaskCountsTests.A_group_counts_every_warning_beneath_it_including_those_beyond_the_number_kept`;
  - `ContinueTests.A_task_that_succeeded_is_an_earlier_success_with_its_whole_outcome_and_does_not_run`;
  - `StepCoreEffectTests.The_first_count_beyond_the_kept_since_a_take_asks_once_to_mark_the_current_snapshot_out_of_date_with_no_time`.
- **StepCore surface:** none, on condition that `TaskSample.Kept`, `KeepWarning(out bool)`, `KeepDetail(int, out bool)`,
  `Input.DetailKept(task, string[])` and `Input.FailureReported(task, string, string[])` keep their shapes. Two tests bind to them:
  `StepCoreEffectTests.cs:262-288` (the first-count test) and `:240-259` (the report test). If any of these moves, those two
  tests are adapted mechanically. Runs against unchanged tests.
- **Tests touched:** none.
- **Depends on:** none.
- **Size:** one session, small.

---

### C-3 A task's outcome is one value its task instance owns

**Premise adjustments.**

1. The core `TaskOutcome` is not only "how a body ended". Its doc says "How a task settled" (`TaskOutcome.cs:3-6`), and it also
   models `Blocked` (`:75`), `LeftBehind` (`:26-27`), `Cancelled` and `ReportedFailure`, none of which is a body ending. Renaming
   the whole type to `BodyEnding` would mislabel those four. So the rename splits it. `BodyEnding` keeps what
   `RunLoop.RunBodyAsync` makes (`Succeeded`, `UnexpectedFailure(e)`, with `EndedByCancellation`), and the four settle forms move
   into `TaskInstance`'s settle rule.
2. The glossary's _Outcome_ includes the status (`GLOSSARY.md:113-115`), but a running task has message, detail and warnings
   before it has a settled status. If the status went into `Outcome` as well, `TaskInstance` would hold it in two places. So the
   status stays `TaskInstance.Status`, and is passed beside the `Outcome`.
3. No exception survives a settle, so the spec's "error" has no field. It is the replacing message and the added detail of an
   unexpected failure. The cause of a blocked task, `BlockedBy`, lives in `Outcome`.

- **Track:** code. **Kind:** structure-only.
- **Current structure** [verified]. The outcome is copied field by field in four places (08b, Change 1, "C field copy"):
  - `TaskInstance.EarlierSuccess` (`TaskInstance.cs:61-71`, 5 fields from `TaskSettledEntry`);
  - `TaskInstance.ToNodeSnapshot` (`:80-96`, 6 outcome fields);
  - the `NodeSnapshot` copy constructor (`NodeSnapshot.cs:18-42`);
  - `TaskSettledEntry.Of` (`JournalEntry.cs:97-108`).

  The rule "cancelled or failed" is spread over four sites:
  - `TaskOutcome.cs:59`: `EndedByCancellation = exception is OperationCanceledException`;
  - `:69`: `OnceStopped`;
  - `Loop/StepCore.cs:376`: `HasStopped ? ended.OnceStopped() : ended`;
  - `TaskInstance.cs:145`: `_failureReported ? ReportedFailure : ended`.

  Today's precedence: `LeftBehind` beats a reported failure (`:151`); a reported failure beats a cancellation after a stop; a
  cancellation exception counts as cancelled only after a stop, and is an unexpected failure otherwise, including during a drain.
- **Target structure:**
  - Rename `src/Dagline/TaskOutcome.cs` to `BodyEnding.cs`: `internal sealed record BodyEnding` with `Succeeded`,
    `UnexpectedFailure(Exception)`, `bool EndedByCancellation`, `ReplacingMessage` and `AddedDetail`.
    - `Input.BodyEnded(task, BodyEnding)` and `Input.Ended` replace `Input.Outcome` (`Loop/Input.cs:108,130`).
    - `RunLoop.RunBodyAsync` (`RunLoop.cs:314-327`) uses `BodyEnding`.
  - Add `internal sealed record Outcome` (`src/Dagline/Outcome.cs`): `Message`, `KeptLines Detail`, `KeptLines Warnings`,
    `FailureKind? Failure`, `NodePath? BlockedBy`, and `static Outcome None`.
  - `TaskInstance` owns one `Outcome _outcome` in place of its six outcome fields. Its reports replace the outcome with `with`.
  - The settle rule in one place, in `TaskInstance.cs`:
    - A private nested `readonly record struct Settling(NodeStatus Status, FailureKind? Failure, NodePath? BlockedBy,
      string? ReplacingMessage, IReadOnlyList<string> AddedDetail)`. It has static members `Succeeded`, `ReportedFailure`,
      `Cancelled`, `LeftBehind` (cancelled, with the message "still running when the run stopped waiting") and
      `Blocked(NodePath cause)`, plus `Unexpected(BodyEnding ended)`.
    - `TaskInstance.Settle(BodyEnding ended, bool afterAStop, DateTimeOffset now)` calls one private static method,
      `Settling SettlingOf(BodyEnding ended, bool failureReported, bool afterAStop)`. It returns `ReportedFailure` if a failure was
      reported, else `Cancelled` if `afterAStop && ended.EndedByCancellation`, else `Unexpected(ended)` for an unexpected failure,
      else `Succeeded`.
    - That method is the only place that compares a reported failure, a cancellation after a stop and an unexpected failure.
    - `Block(cause)` settles with `Settling.Blocked(cause)`, and `LeaveBehind()` with `Settling.LeftBehind`, which wins over a
      reported failure as today.
    - `SettleWith(Settling, now)` (today `:349-362`) applies it to `_outcome`.
    - `StepCore.BodyEnded` passes `afterAStop: HasStopped` and no longer calls `OnceStopped`.
  - `NodeSnapshot` holds `internal Outcome Outcome { get; init; } = Outcome.None`.
    - The public `Message`, `Failure`, `BlockedBy`, `Detail`, `DetailOmitted`, `Warnings` and `WarningsOmitted` become get-only
      members that read it. Their public surface is unchanged: `internal init` is not in `PublicAPI.*.txt`.
    - The copy constructor copies one reference.
  - `TaskSettledEntry.Of(NodeSnapshot, DateTimeOffset)` reads `settled.Outcome`.
  - Add a new *method* `TaskSettledEntry.ToOutcome()`. It must not be a property, or the journal would serialize it.
    `TaskInstance.EarlierSuccess` takes `recorded.ToOutcome()`.
  - The positional parameters of `TaskSettledEntry` and their order are the file format. They do not change.
- **Steps:**
  1. Rename and split `TaskOutcome`.
  2. Add `Outcome`.
  3. Move `TaskInstance` onto it, and put the settle rule in one method.
  4. Change `StepCore.BodyEnded` (`:371-390`).
  5. Change `NodeSnapshot` and the two `TaskSettledEntry` mappings.
  6. Run the benchmarks (`dotnet run -c Release --project benchmarks/Dagline.Benchmarks`) before and after. If a new `Outcome`
     per report shows in allocation, keep plain fields in `TaskInstance` and build the `Outcome` once per `ToNodeSnapshot`.
- **What gets deleted:** `TaskOutcome.OnceStopped`, the six outcome fields of `TaskInstance`, six assignments in
  `ToNodeSnapshot`, six lines of the `NodeSnapshot` copy constructor, and the rule's sites at `StepCore.cs:375-376` and
  `TaskInstance.cs:145`.
- **Not in scope:** `Dagline.Testing.TaskOutcome` (public, `src/Dagline.Testing/TaskOutcome.cs`). It still copies `NodeSnapshot`'s
  public members. Changing it would change public API.
- **Tests that prove intent is preserved:**
  - `StopTests.A_body_that_ends_with_any_cancellation_exception_after_a_stop_is_cancelled`,
    `A_body_that_throws_anything_else_after_a_stop_is_failed_and_blocks_its_dependents`,
    `A_reported_failure_followed_by_a_cancellation_after_a_stop_is_a_reported_failure` and
    `A_cancelled_task_keeps_its_message_detail_warnings_and_frozen_progress`;
  - `DrainTests.A_cancellation_exception_from_a_task_during_a_drain_is_a_failure`;
  - `FailureTests.A_cancellation_exception_that_escapes_a_body_is_an_unexpected_failure` and
    `An_exception_that_gives_no_message_fails_its_task_under_the_name_of_its_type`;
  - `ReportedFailureTests.A_task_that_calls_Fail_and_then_lets_another_exception_escape_still_ends_as_a_reported_failure`;
  - `GracePeriodTests.A_task_left_behind_after_it_reported_a_failure_is_cancelled_and_blocks_nothing` and
    `A_task_left_behind_keeps_its_warnings_detail_and_frozen_progress_and_its_message_is_replaced`;
  - `ContinueTests.A_task_that_succeeded_is_an_earlier_success_with_its_whole_outcome_and_does_not_run`;
  - `BlockingTests`, and the T-1 fixtures, which check that every stored field survives a write and a read.
- **StepCore surface changes.** The rename only. Each test is adapted mechanically: `TaskOutcome.` becomes `BodyEnding.`.
  - In `StepCoreEffectTests`:
    - `With_no_journal_the_start_and_a_body_s_end_each_publish_then_start_bodies_in_one_list` (`:27`);
    - `On_a_journal_each_write_is_the_last_effect_and_what_follows_it_waits_for_its_result` (`:54,62`);
    - `A_failure_s_settle_records_the_tasks_it_blocks_in_its_write_and_what_follows_waits_for_its_result` (`:91`, `UnexpectedFailure`);
    - `A_continuing_run_records_its_set_asides_with_its_start_and_its_earlier_successes_get_no_event` (`:127`);
    - `A_steps_events_and_entries_share_the_time_of_its_input_across_its_writes` (`:148`);
    - `The_snapshots_of_one_steps_events_show_a_running_tasks_progress_as_sampled_at_the_first_of_them` (`:185,191`);
    - `On_a_journal_a_steps_events_share_one_sample_of_a_running_tasks_progress_across_its_writes` (`:216`);
    - `While_a_write_is_under_way_the_core_takes_no_input_but_its_result` (`:236`);
    - `A_report_that_is_an_event_is_published_any_other_marks_the_current_snapshot_out_of_date_and_once_settled_none_gives_anything` (`:251`);
    - `The_first_count_beyond_the_kept_since_a_take_asks_once_to_mark_the_current_snapshot_out_of_date_with_no_time` (`:286`).
  - In `SlotTryTests`: the `StepThrough` helper (`:70`), which serves both tests,
    `Tasks_behind_one_small_limit_cost_at_most_two_slot_tries_each_plus_the_max_running_tasks` and
    `Tasks_behind_two_small_limits_some_holding_both_cost_at_most_three_slot_tries_each`.
  - The `TaskSettledEntry` positional constructor calls (`StepCoreEffectTests.cs:115,423`) do not change.
- **Tests touched:** the 12 tests above. The edit is a rename of an identifier, nothing more.
- **Depends on:** C-2.
- **Size:** one session, medium.

---

### C-4 A checkpoint has one home

- **Track:** code. **Kind:** structure-only. Refusal semantics stay exactly as they are.
- **Current structure** [verified]:
  - Two cells hold a task's checkpoint:
    - `TaskInstance.Checkpoint` (`TaskInstance.cs:55`): seeded by the constructor at `StepCore.cs:139`, changed by
      `ChangeCheckpoint` (`:329`) from `StepCore.AfterTheSaveIsWritten` (`:776-782`), and read by `IsCheckpointChangedBy` (`:322`).
    - `Loop/TaskCheckpoints` (`TaskCheckpoints.cs:8-28`): seeded from `StepCore.CheckpointOf` (`StepCore.cs:169-173`) at
      `RunLoop.cs:76`, written by the loop in `RunLoop.AnswerSave` (`RunLoop.cs:245`), and read from body threads through
      `LoopTaskRun.CheckpointOf` (`LoopTaskRun.cs:79`).
  - The loop also picks the refusal for a failed write: `RunLoop.AnswerSave` (`:231-247`) wraps the failure carried in
    `Effect.JournalError` into `new JournalWriteException(notWritten, Source.Current)` (`:241`). The status refusal is already the
    core's: `TaskInstance.CheckpointChangeRefusal` (`:314-316`), carried in `Effect.Refusal`.
- **Target structure:**
  - `StepCore` owns the one `TaskCheckpoints`, made in its constructor beside `Samples`. Each task is seeded with
    `journal?.CheckpointAt(task.Path) ?? ""`, and an earlier success with `""`. It is exposed as `StepCore.Checkpoints`.
  - `RunLoop` passes `_core.Checkpoints` to `LoopTaskRun`, and no longer constructs or writes one.
  - `TaskCheckpoints.Saved` is called by the core alone, in `AfterTheSaveIsWritten`, before it adds `Effect.SaveMade`. A no-op
    clearing changes nothing.
  - `TaskCheckpoints` gains `IsChangedBy(task, text)`, which replaces `TaskInstance.IsCheckpointChangedBy`.
  - `TaskInstance` loses `Checkpoint`, its constructor parameter `checkpoint`, `IsCheckpointChangedBy` and `ChangeCheckpoint`. It
    keeps `CheckpointChangeRefusal`, which is a rule about the task's status.
  - The core builds every refusal. `Effect.AnswerSave` carries `Refusal` alone, which is null for a save that was made.
    `SaveNotWritten(task, save, failure)` becomes `SaveRefused(task, save, new JournalWriteException(failure, _source.Current))`.
    `_source` is the same `CurrentSnapshot` the loop publishes into (`RunLoop.cs:74-75`).
  - `RunLoop.AnswerSave` becomes "refuse with the refusal, or mark the save made".
- **Why the read stays safe and visible:** `TaskCheckpoints` keeps its `Volatile` read and write (`TaskCheckpoints.cs:24,27`).
  The core writes the cell on the loop's thread before the `AnswerSave` effect that completes the save, so a body that resumes
  from the save reads the new text. That is what `TaskContext.SaveCheckpointAsync` promises: "reads the new text from the moment
  the save completes" (`TaskContext.cs:413`).
- **Why the exception's snapshot is unchanged [inferred]:** for a save whose own write failed, `SaveNotRecorded` adds the answer
  before `StartWhatFits` adds the stop (`StepCore.cs:918-934`). For a save after an earlier failure, the answer is the only effect
  (`:755-758`). So, as the core decides, `_source.Current` is the snapshot the loop would read when it carries the answer out.
  `FailedJournalWriteTests.cs:320` checks exactly that (`Stop` is null, the task is running).
  - If C-9 lands, the core builds `new JournalWriteException(failure)` and `_source` is not read.
- **Refusal sites that stay as they are:**
  - `TaskInstance.CheckpointChangeRefusal` (task settled or let go of);
  - `CheckpointSave.RefuseAsTheRunHasEnded` from `Inbox.LetGo` (`Loop/Inbox.cs:88-92`);
  - `RunLoop.cs:170` `_lastSave?.Refuse(fault)` (a fault in the loop, not a decision of the core);
  - `TaskContext`'s synchronous refusals (null, size, token).
- **Steps:**
  1. Move the ownership of `TaskCheckpoints` into `StepCore`.
  2. Remove the checkpoint members of `TaskInstance`.
  3. Move the build of the exception into `StepCore` (`SaveCheckpoint` `:755-758`, `SaveNotRecorded` `:788-793`).
  4. Simplify `Effect.AnswerSave` (`Effect.cs:46-50,64-69,97-103`) and `RunLoop.AnswerSave`.
  5. Delete `RunLoop._checkpoints` (`:39,76`) and `StepCore.CheckpointOf`.
  6. Update the XML docs on `LoopTaskRun` (`:11-14`), `Effect` and `RunLoop`.
- **What gets deleted:** `TaskInstance.Checkpoint`, `ChangeCheckpoint`, `IsCheckpointChangedBy` and the `checkpoint` constructor
  parameter; `StepCore.CheckpointOf`; `RunLoop._checkpoints` and its write; the use of `Effect.JournalError` for `AnswerSave`.
- **Tests that prove intent is preserved:**
  - `CheckpointSaveTests`, all 8, including `A_save_completes_only_once_the_loop_has_written_its_entry_flushed_to_the_disk_and_then_reads_back`,
    `A_save_with_no_journal_is_an_input_too_and_the_checkpoint_reads_back_once_the_loop_has_answered_it` and
    `A_fault_in_the_loop_answers_the_save_it_has_taken_with_the_fault_and_refuses_the_saves_still_queued`;
  - `CheckpointTests`, all 15, including `Checkpoint_is_empty_when_there_is_none_and_reads_back_the_latest_save_or_clearing_within_a_run`,
    `Clearing_when_there_is_no_checkpoint_writes_nothing`, `A_save_or_clearing_after_the_task_has_settled_throws` and
    `A_save_or_clearing_after_the_run_has_let_go_of_the_task_throws_and_is_not_handed_back`;
  - `FailedJournalWriteTests.A_checkpoint_save_whose_write_fails_throws_to_the_task_and_is_answered_before_the_stop_is_applied`,
    `A_save_made_after_an_earlier_write_failed_is_refused_with_that_failure_and_nothing_more_is_written` and
    `A_checkpoint_save_that_cannot_be_written_throws_to_the_task_stops_the_run_and_the_run_ends_unrecorded_with_the_error`;
  - `TaskHarnessContinueTests`, all 8.
- **StepCore surface:** none. The constructor keeps its four arguments, and no test reads `CheckpointOf`, an `Effect.Save*`
  factory, `Effect.Refusal` or `Effect.JournalError`. `StepCoreEffectTests.Described` prints `AnswerSave` through its default
  arm, and no test there saves. `UnreadSource.Current` throws, but no `StepCoreEffectTests` test reaches a failed save. Runs
  against unchanged tests.
- **Tests touched:** none.
- **Depends on:** none. It edits `TaskInstance` beside C-3, so land it after C-3 to avoid conflicts.
- **Size:** one session, medium.

---

### C-5 The snapshot says why Dagline stopped a run

**Premise adjustments.**

1. The journal error is carried by `RunEnded.JournalError` and `RunResult.JournalError`, not by the snapshot. So the answer for
   "what the journal is missing" goes on `RunEnded`, the type both summaries read it from, and not on `Snapshot`.
2. `PlainTextLines.Requested` (`:126-138`) reads the event's `By`, not `StopState`. It must read `snapshot.Stop` instead; the
   snapshot of `StopRequested` always carries the stop.
3. The spec's "later-run warning gating" covers two rules both reporters restate:
   - the left-for-a-later-run gate, at `PlainTextLines.cs:176-180` and `Spectre/Summary.cs:128-140`;
   - the earlier-successes warning sum, at `PlainTextLines.cs:249,259-265` and `Summary.cs:98,110-118`.

   This item covers both.

- **Track:** code. **Kind:** public API addition, non-breaking.
- **Current structure** [verified]:
  - Two reporters each decide that `StopRequester.Dagline` means the journal write failed:
    - `PlainTextLines.cs:131` (`"stop requested by Dagline, journal write failed"`, the constant at `:16`);
    - `Spectre/StopBanner.cs:48-51`, an `if` with no else. A second reason for a Dagline stop would print a false reason.
  - The journal-error line is chosen by `Outcome is RunOutcome.Unrecorded` at `PlainTextLines.cs:116-119` and
    `Summary.cs:51-62`.
- **Target structure (public, `src/Dagline`):**
  - `public enum StopReason { AppAsked, JournalWriteFailed }` (`src/Dagline/StopReason.cs`).
  - `StopState.Reason { get; }`, set by the internal constructor (`StopState.cs:6`).
    - `StepCore.ApplyStop` (`:843-856`) takes the reason: `Stop(StopRequester.App)` from an input gives `AppAsked`, and
      `StartWhatFits` (`:560-563`) gives `JournalWriteFailed`.
    - The stop of a token cancelled before the start (`:359-362`) gives `AppAsked`.
  - `RunEnded.JournalListsTheRunAsDied { get; }`. It is true when `JournalError` is set and `Outcome` is not `Unrecorded`, so that
    only the run's end could not be written and `Journals.ListAsync` lists the run as `JournalEnding.Died`.
  - `Snapshot.LeftForALaterRun { get; }` (int). It is 0 with no journal, and `Counts.Unsucceeded` otherwise.
  - `Snapshot.EarlierSuccessesWarningCount { get; }` (int): the sum of `WarningCount` over `EarlierSuccessesWithWarnings`.
  - Every value is decided by a rule the core owns, and both reporters ask it (_Smallest surface_). The wording stays with each
    reporter.
  - `StopBanner` prints its reason on `stop.Reason is StopReason.JournalWriteFailed`. `PlainTextLines.Requested` switches on
    `snapshot.Stop!.Reason`, keeping the throwing default arm.
  - Both `NotRecorded` methods read `JournalListsTheRunAsDied`. Both later-run sections and both earlier-warning lines read the
    new snapshot members.
- **Steps:**
  1. Add `StopReason` and `StopState.Reason`, and thread the reason through `StepCore.Stop`/`ApplyStop`.
  2. Add the three answers, with full XML docs (ordering, when null or zero).
  3. Fix the XML docs that restate "Dagline means the journal failed": `StopRequester.cs:9`, `StopState.By` (`StopState.cs:27-31`),
     and the remarks of `JournalWriteException` (`:10-14`). They point to `StopState.Reason`.
  4. Rebind `PlainTextLines.cs:116-119,126-138,176-180,249-265`.
  5. Rebind `StopBanner.cs:48-51` and `Summary.cs:51-62,98-118,126-140`.
  6. Update the docs and CHANGELOG below.
- **PublicAPI.Unshipped.txt (`src/Dagline`), lines to add:**
  - `Dagline.StopReason`
  - `Dagline.StopReason.AppAsked = 0 -> Dagline.StopReason`
  - `Dagline.StopReason.JournalWriteFailed = 1 -> Dagline.StopReason`
  - `Dagline.StopState.Reason.get -> Dagline.StopReason`
  - `Dagline.RunEnded.JournalListsTheRunAsDied.get -> bool`
  - `Dagline.Snapshot.LeftForALaterRun.get -> int`
  - `Dagline.Snapshot.EarlierSuccessesWarningCount.get -> int`
- **docs/articles to update:**
  - `reporters.md`: `:28` (the `StopRequested` row: who asked, now with the reason on the snapshot), `:183` (a failed journal
    write), `:337` (the `StopState` facts gain `Reason`), the snapshot member table near `:92`, and the summary sections at
    `:482` and `:490-491`;
  - `running-and-stopping.md:320-322` (a stop by Dagline: read `Snapshot.Stop.Reason`);
  - `terminal-ui.md:164` (the banner example: the reason comes from `StopState.Reason`).
- **CHANGELOG `[Unreleased]` → Added:**
  - `StopState.Reason` (`StopReason.AppAsked`, `StopReason.JournalWriteFailed`) says why a run was stopped, so a reporter no
    longer infers it from `By`;
  - `RunEnded.JournalListsTheRunAsDied`, `Snapshot.LeftForALaterRun` and `Snapshot.EarlierSuccessesWarningCount` answer what
    both built-in summaries ask.
- **What gets deleted:** the `StopRequester.Dagline` inference in both reporters, the two `Outcome is RunOutcome.Unrecorded`
  choices, the two `Journal is null || Unsucceeded == 0` gates, and the two `earlier.Sum(task => task.WarningCount)`.
- **Tests that prove intent is preserved:**
  - `PlainTextJournalTests.A_stop_Dagline_asked_for_and_an_unrecorded_end_each_read_as_a_failed_journal_write_and_the_summary_says_so`,
    `A_stop_Dagline_asked_for_with_no_grace_period_limit_reads_as_waiting_for_the_running_tasks`,
    `A_run_whose_end_alone_could_not_be_written_reads_as_its_outcome_with_the_error_and_the_summary_says_it_is_listed_as_died`,
    `A_new_journal_with_no_description_is_named_by_its_id_and_run_and_its_unfinished_tasks_are_left_for_a_later_run`,
    `A_complete_run_on_a_journal_leaves_nothing_for_a_later_run` and
    `A_warning_added_in_a_continuing_run_is_listed_above_the_line_for_the_warnings_of_earlier_successes`;
  - `SummaryTests` (Spectre): `A_continuing_run_names_its_journal_and_says_what_a_later_run_has_left_and_what_was_set_aside`,
    `An_unrecorded_run_says_so_and_gives_the_error_under_its_outcome`,
    `A_run_whose_end_alone_could_not_be_written_keeps_its_outcome_and_says_the_journal_lists_it_as_died` and
    `Each_task_with_warnings_lists_those_it_kept_and_counts_those_it_did_not`;
  - `AsciiTests.cs:95`;
  - `FailedJournalWriteTests.A_write_that_fails_after_the_app_s_own_stop_publishes_no_second_stop_and_the_snapshot_still_says_the_app_asked`;
  - `SnapshotAnswerTests.The_facts_of_a_stop_the_app_asked_for_say_the_app_asked`;
  - the banner for a STOPPING after a journal failure. `StopBanner.cs:48` has no Spectre test today; T-8 adds one. So the new
    members are proven only through what the reporters print and through T-8's banner test. A test that asserts each new member
    directly is follow-up test work, not this item.
- **StepCore surface:** none. `ApplyStop` is private. `Input.Stop(StopRequester)` keeps its shape, and the effect descriptions
  of `StepCoreEffectTests.cs:291-332` ("publish stop requested") do not read the reason. Runs against unchanged tests.
- **Tests touched:** none.
- **Depends on:** T-8.
- **Size:** one session, medium.

---

### C-6 The read model depends on no engine internals

- **Track:** code. **Kind:** structure-only.
- **Current structure** [verified]:
  - `NodeSnapshot.WithProgress`/`HasProgress` (`NodeSnapshot.cs:285-290`) take `ProgressSample`, which is declared in
    `Loop/TaskSample.cs:183`, beside the lock-guarded sample.
  - `SnapshotTaker` (`SnapshotTaker.cs:30-35`) reads engine-mutable types:
    - `Slots` (`TallyLength`, `CopyTo` and `Version` at `:83-88`; `RunningTasksIn` and `LimitsIn` at `:123-127`);
    - `TaskSamples` (`:223-233`);
    - `TaskInstance`: `Record(int, TaskInstance)` (`:72`), with `Dictionary<int, object>` told apart by a cast (`:45`, `:94`).
  - `RollUp.TaskChanged(task, RunEvent? produced, warningCount)` switches on the public `TaskStatusChanged` and `WaitingChanged`
    (`RollUp.cs:136-149`). `StatusCounts.Count(WaitingChanged)` takes the event (`StatusCounts.cs:38-42`).
  - `SnapshotJournal` is declared at the end of `SnapshotTaker.cs` (`:249-259`). This is a file-placement edge from `Snapshot`
    to `SnapshotTaker.cs`.
- **Target structure:**
  - `ProgressSample` moves to `src/Dagline/ProgressSample.cs`, in the read model. `CountsBeyondKept` stays in `Loop/`.
  - `SnapshotJournal` moves to `src/Dagline/SnapshotJournal.cs`.
  - `SnapshotTaker` takes no `Slots`, `TaskSamples` or `TaskInstance`. Its constructor takes:
    - `atTheStart`, `positions` and `SnapshotJournal journal`, as today;
    - `LimitUses` (new, internal, sealed, read model), made from the graph's limit names and `LimitSizes`. It holds
      `RunningTasksIn(tally)` and `LimitsIn(tally)`, moved from `Slots.cs:48-69`, which are pure;
    - `Func<int, NodeSnapshot> nodeAt` (the core passes `position => _instances[position]!.ToNodeSnapshot()`);
    - `Func<int, int> sampleVersionAt` and `Func<int, ProgressSample> readSampleAt`, made once from `TaskSamples`.
  - `Record(int position)` marks a task to build at close, which keeps today's lazy build. `Record(int, NodeSnapshot)` stays.
    `_sinceLastChange` becomes `Dictionary<int, NodeSnapshot?>`.
  - `Close(milestones, runCounts, slotTally)` is handed the tally. `Slots` gains `int[] Tally()`, which returns the same array
    until `Version` changes; the cache moves from `SnapshotTaker._tally`/`_tallyVersion`.
  - Delegates and not an interface: an interface with only `TaskSamples` or `TaskInstance` behind it would breach _Abstractions
    are earned_.
  - `TaskChange` gains `StatusMove? Move`, a new `readonly record struct StatusMove(NodeStatus From, NodeStatus To)`, and
    `bool? WaitBegan`.
    - `TaskInstance.Moved`, `StayReady`, `OpenWaitingScope` and `EndWaiting` set them.
    - `RollUp` gets `TaskMoved(task, from, to)`, `TaskWaitChanged(task, began)` and `WarningCountIs(task, count)`, called from
      `StepCore.Apply` (`:960-972`).
    - `StatusCounts.Count(bool began)` replaces `Count(WaitingChanged)`.
    - No `RunEvent` type is named in `RollUp` or `StatusCounts`.
- **Cycle check:** state the result in the PR. Do not force it. The 40-file cycle closes at `TaskBody -> TaskContext ->
  LoopTaskRun` (`TaskBody.cs:29`, `TaskContext.cs:60,63`).
  - Cutting it would need `TaskContext` to depend on an interface that only `LoopTaskRun` implements, which is not an earned
    abstraction and is named by no ADR. So this item leaves it, and says so.
  - What this item does remove: the edges `SnapshotTaker -> TaskInstance`, `SnapshotTaker -> Slots` and the file artifact
    `Snapshot -> SnapshotTaker.cs`. Removing them cuts both loops of the 10-file read-model cycle.
  - Check afterwards [inferred]: no file of `Snapshot`, `NodeSnapshot`, `SnapshotTaker`, `RollUp` or `StatusCounts` names a type
    under `Loop/` or `TaskInstance`.
- **Steps:**
  1. Move the files.
  2. Add `LimitUses`, `Slots.Tally()` and the new `SnapshotTaker` constructor.
  3. Update the wiring in the `StepCore` constructor (`:144-155`) and in `ChangeSinceLastEvent` (`:987-992`).
  4. Make the `TaskChange` and `RollUp` changes.
  5. Fix the docs and comments that name the old shapes: `SnapshotTaker` remarks, `TaskChange.cs:3-9`.
- **What gets deleted:** `SnapshotTaker.Record(int, TaskInstance)`, `Dictionary<int, object>` and its cast,
  `SnapshotTaker._tally`/`_tallyVersion`, `Slots.RunningTasksIn`/`LimitsIn`, and the `switch (produced)` in
  `RollUp.TaskChanged`.
- **Tests that prove intent is preserved:**
  - `ProgressTests`, all 7;
  - `TaskReportTests.The_snapshot_handed_with_an_event_shows_each_running_tasks_progress_as_sampled_for_the_step_its_event_is_published_in`,
    `Progress_is_frozen_when_its_task_settles_and_a_report_on_a_task_that_is_not_running_changes_nothing`,
    `A_group_counts_the_waiting_tasks_beneath_it_as_the_loop_applies_their_waits_and_not_once_they_settle` and
    `A_group_keeps_its_counts_value_while_only_warnings_beneath_it_change`;
  - `TaskCountsTests.A_warning_beyond_the_number_kept_is_counted_in_a_group_two_levels_above_its_task_and_publishes_nothing`;
  - `LimitUseTests`;
  - `FailedJournalWriteTests.A_start_entry_whose_write_fails_starts_nothing_and_the_task_gives_back_its_slots_and_stays_ready`
    (`StayReady` moves the counts back);
  - `StepCoreEffectTests.The_snapshots_of_one_steps_events_show_a_running_tasks_progress_as_sampled_at_the_first_of_them`,
    `On_a_journal_a_steps_events_share_one_sample_of_a_running_tasks_progress_across_its_writes` and
    `A_start_write_that_fails_starts_no_body_and_the_stop_in_its_place_writes_nothing_before_the_end`
    (`RunningTasks.InUse == 0`);
  - `SlotTryTests`, both (the slot tally).
- **StepCore surface:** none. The constructor, `Samples`, `SnapshotAfter`, `TakeSnapshot` and `SlotTries` keep their shapes. Runs
  against unchanged tests.
- **Tests touched:** none.
- **Depends on:** C-3.
- **Size:** one session, medium to large. If it is too big, split the `RollUp`/`TaskChange` part into a second issue.

---

### C-7 The grace period travels with its effect

- **Track:** code. **Kind:** structure-only.
- **Current structure** [verified]:
  - The grace period is held twice:
    - `StepCore._gracePeriod` (`StepCore.cs:69`, set at `:124`, decides at `:829`, `:847-855`);
    - `RunLoop._gracePeriod` (`RunLoop.cs:42`, set at `:67`, used by `StartGracePeriod` at `:334`).
  - `Effect.StartGracePeriod` is a static property with no data (`Effect.cs:87`).
  - A token already cancelled at the start reaches the core as `Input.StartStopped` (`Input.cs:104`, `RunLoop.cs:102-103`). It is
    applied by calling `ApplyStop(StopRequester.App)` directly (`StepCore.cs:359-362`), so it skips the guard of `Stop`
    (`:823-826`) and its zero-grace and end handling (`:829-835`).
- **Target structure:**
  - `Effect.StartGracePeriod(TimeSpan gracePeriod)` is a factory. It sets a new field on `Effect`, `TimeSpan GracePeriod`.
    `StepCore.ApplyStop` passes `_gracePeriod`.
  - `RunLoop.CarryOut` passes `effect.GracePeriod` to `StartTimer`. `RunLoop._gracePeriod` and its constructor line are deleted.
    `RunSettings.GracePeriod` is read by the core alone.
  - `AfterTheRunStartIsWritten` calls `Stop(StopRequester.App)` and returns, in place of `ApplyStop(...)` followed by
    `StartWhatFits()`. `Stop` applies the guard, then runs `EndIfDone`.
  - This is equivalent [verified by reading]. At that point nothing is running, the life is `Running`, and
    `StartWhatFits` with a stop applied does nothing but `EndIfDone` (`:566-569`). After a failed run-start write, `HasStopped`
    is true either way (`:560`).
- **Steps:**
  1. Change `Effect`: factory and field.
  2. Pass the grace period in `StepCore.ApplyStop` (`:852`).
  3. Delete the field and the constructor line in `RunLoop`, and have `StartGracePeriod` take the effect's value.
  4. Route the stop before the start through `Stop`.
  5. Update the XML docs on `EffectKind.StartGracePeriod` (`Effect.cs:27-32`) and `RunLoop.StartGracePeriod`.
- **What gets deleted:** `RunLoop._gracePeriod`, the static `Effect.StartGracePeriod`, and the direct `ApplyStop` call at
  `StepCore.cs:361`.
- **Tests that prove intent is preserved:**
  - `StopTests.A_token_cancelled_before_the_run_starts_starts_nothing_and_the_run_is_stopped` and
    `A_token_passed_to_a_second_run_after_the_first_has_ended_stops_that_run_from_its_start`;
  - `EndingEarlyTests.A_token_cancelled_before_the_call_goes_with_the_start_on_the_thread_pool`,
    `A_limited_grace_period_ends_the_wait_only_when_it_runs_out_on_the_run_s_clock_and_no_drain_or_stop_asked_again_shortens_it`,
    `An_unlimited_grace_period_waits_for_the_running_task_however_long_it_takes` and
    `A_stop_with_a_zero_grace_period_before_a_body_s_end_lets_go_of_the_task_and_its_end_changes_nothing`;
  - `GracePeriodTests.When_the_grace_period_runs_out_the_run_lets_go_of_its_running_tasks_in_declaration_order` and
    `The_snapshot_carries_the_grace_period_and_the_deadline`;
  - `FailedJournalWriteTests.The_run_s_start_entry_failing_publishes_the_run_s_start_and_the_ready_events_and_starts_nothing`;
  - `StepCoreEffectTests.A_stop_signals_the_tasks_and_starts_the_grace_period_before_the_stop_is_published` and
    `A_stop_with_a_zero_grace_period_publishes_the_grace_end_before_the_write_of_the_tasks_it_lets_go_of`.
- **StepCore surface:** none. The tests match on `EffectKind.StartGracePeriod` (`StepCoreEffectTests.cs:394`), never on the
  `Effect.StartGracePeriod` member. `Input.Start` and `Input.Stop` keep their shapes, and `Input.StartStopped` is not used in
  either file. Runs against unchanged tests.
- **Tests touched:** none.
- **Depends on:** none.
- **Size:** one session, small.

---

### C-8 StepCore is pure and the residue goes

**Premise adjustment.** The timer maximum is not reachable from `Dagline.Testing`. `ClockWaitRules.Maximum`
(`ClockWaitRules.cs:15`) is internal, and `Dagline.Testing` uses Dagline's public API only, with no `InternalsVisibleTo`
(AGENTS.md Rules). So `InstantClock._maxTime` (`src/Dagline.Testing/InstantClock.cs:44`) is left as it is. Of the reporter
switches, only one site in `src/` should notice a new event (see below).

- **Track:** code. **Kind:** structure-only.
- **Current structure and targets** [verified]:
  1. **Environment.**
     - Today: `StepCore` reads `Environment.UserName` and `Environment.MachineName` as it initialises its fields
       (`StepCore.cs:71-72`), for `RunStartedEntry` (`:314-321`). This is its only ambient read (04-s2 `:80`).
     - Target: `RunSettings` gains `public string User { get; init; } = ""` and `public string Machine { get; init; } = ""`.
       `Run.Start` (`Run.cs:122`) sets them from `Environment` with `with`, and `StepCore` reads `settings.User` and
       `settings.Machine`. `RunSettings.From(graph, options)` keeps its signature.
  2. **Comments that narrate history.**
     - `HeldTasks.cs:21-23`: delete the paragraph ("Trying again every task… grew with the square…"), or rewrite it as a present-tense
       constraint: "each held task is tried at most once per limit given back".
     - `JournalFold.cs:33`: rewrite the comment only, for example "A description in a journal may hold line breaks: the format never
       forbade them". The `LineBreaks.OneLineOrNone` shim stays.
  3. **One default for durability.**
     - Today: `JournalDurability.FlushedToDisk` is restated as the default at `Journal.cs:61` and `:113`.
     - Target: `internal const JournalDurability DefaultDurability = JournalDurability.FlushedToDisk` in `Journal`, used by both
       parameters. The compiled default value is the same, so the PublicAPI lines (`PublicAPI.Unshipped.txt:39-40`) do not change
       [inferred].
  4. **Timer maximum:** left (see the premise adjustment).
  5. **Switches over `RunEvent` in `src/`** (08b, "Closed sets"):
     - `PlainTextLines.About` (`PlainTextLines.cs:24-55`): `_ => []` silently drops any new event. Replace it with an explicit
       `TaskStatusChanged { To: NodeStatus.Ready or NodeStatus.Blocked } => []`, because blocked lines are printed by the reporter's
       streak (`PlainTextReporter.cs:174-185`). End with `_ => throw new UnreachableException()`, as `DependencyKindRules.cs:32`
       does. `RunEvent` is closed (`private protected` constructor, `RunEvent.cs:31`), so only a change in Dagline reaches it.
     - Left on purpose: `HeardEvents.After` (`Spectre/HeardEvents.cs:19-23`), which keeps only `WarningAdded`, and
       `Display.Draw` (`Spectre/Display.cs:54-64`), which treats only the start and the end specially. Both ignore every other
       event by design.
     - `RollUp.TaskChanged` is removed by C-6.
     - `PlainTextReporter.Handle` uses `is` checks, not a switch.
     - Not touched: `tests/Dagline.TestSupport/EventLine.cs` (`_ => ToString()`) and `RecordingReporter.cs` are test code.
- **Steps:** one commit per numbered part above. No `docs/` change; the CHANGELOG needs no entry because there is no behaviour change.
- **What gets deleted:** `StepCore._user` and `_machine`, the history paragraph, the second literal default, and the silent
  default arm in `PlainTextLines.About`.
- **Tests that prove intent is preserved:**
  - `JournalListingTests.A_journal_whose_run_ended_complete_is_listed_with_each_field` (asserts `Environment.UserName` and
    `Environment.MachineName`, `:36-37`);
  - `JournalCompatibilityTests.A_version_1_journal_is_listed_with_each_field_it_recorded`;
  - `JournalDurabilityTests.By_default_a_journal_is_flushed_to_the_disk_and_handed_to_the_operating_system_it_is_never_flushed`;
  - every `PlainTextReporterTests` and `PlainTextJournalTests` test (each event's line, and the blocked streak);
  - `HeldTaskOrderTests` and `SlotTryTests` (a comment only; no change in behaviour).
- **StepCore surface:** none. `RunSettings.From(graph, options)` keeps its signature, and the new members have defaults. Entries
  in `StepCoreEffectTests` are described without the user or the machine (`:404-414`). Runs against unchanged tests.
- **Tests touched:** none.
- **Depends on:** none.
- **Size:** one session, small.

---

### C-9 (breaking, optional) Remove `JournalWriteException.Snapshot`

- **Track:** code. **Kind:** breaking.
- **Current structure** [verified]:
  - The constructor is `internal JournalWriteException(Exception innerException, Snapshot snapshot)`
    (`JournalWriteException.cs:26`), with the property `Snapshot` (`:32-37`).
  - It is built at one site, `RunLoop.cs:241`, for checkpoint saves. After C-4 that site is in `StepCore`.
  - It is read by nothing in `src/`, the samples or Spectre (04-s5 notes).
  - It is asserted once, at `FailedJournalWriteTests.cs:320`.
  - `Dagline.JournalWriteException.Snapshot.get -> Dagline.Snapshot!` is in `PublicAPI.Shipped.txt:110`: it shipped in 0.1.0.
- **Target structure:** `internal JournalWriteException(Exception innerException)`, with no `Snapshot` member. The core, or the
  loop before C-4, builds it from the failure alone.
- **Steps:**
  1. Delete the property and the constructor parameter. Update the construction site.
  2. Fix the XML docs that mention the snapshot:
     - `TaskContext.cs:430-433` ("the exception carries the snapshot as of the failed save");
     - `Effect.cs:66-69`;
     - `RunLoop.cs:226-230`;
     - `JournalWriteException.cs`.
  3. Update the docs, the PublicAPI file and the CHANGELOG as below.
- **PublicAPI.Unshipped.txt (`src/Dagline`), line to add:**
  - `*REMOVED*Dagline.JournalWriteException.Snapshot.get -> Dagline.Snapshot!`

  The shipped line stays in `PublicAPI.Shipped.txt` until the release, per `CONTRIBUTING.md:69-70`.
- **docs/articles to update:** `running-and-stopping.md:328`. Drop "with the snapshot as of that save". To learn the run's state
  at that moment, a task reads `TaskContext` or the run's current snapshot.
- **CHANGELOG `[Unreleased]` → Breaking changes:** "**Breaking:** `JournalWriteException.Snapshot` is removed. The exception
  carries the file system's failure in `InnerException`. Read the run's state from `Run.Current` or the reporter's snapshot."
- **What gets deleted:** the `Snapshot` property, the constructor parameter, and the read of `Source.Current` (in the loop, or
  `_source.Current` in the core after C-4).
- **Tests that prove intent is preserved:**
  - `FailedJournalWriteTests.A_checkpoint_save_whose_write_fails_throws_to_the_task_and_is_answered_before_the_stop_is_applied`.
    After the assertion is deleted, the same test still asserts `stoppedWhenAnswered.ShouldBe(false)` (`:317`), which is what
    the snapshot assertion proved: the save was answered before the stop. It also still asserts `InnerException` is an
    `IOException`, `readBack == ""`, and the order of the reporter's lines.
  - `A_checkpoint_save_that_cannot_be_written_throws_to_the_task_stops_the_run_and_the_run_ends_unrecorded_with_the_error`;
  - `A_save_made_after_an_earlier_write_failed_is_refused_with_that_failure_and_nothing_more_is_written`.
- **StepCore surface:** none. Runs against unchanged tests, except for the one mechanical deletion below.
- **Tests touched:** delete `FailedJournalWriteTests.cs:320` (`(thrown.Snapshot[saves.Path].Status, thrown.Snapshot.Stop)
  .ShouldBe(...)`).
- **Depends on:** none. If C-4 has landed, the one construction site is in `StepCore` rather than at `RunLoop.cs:241`.
- **Size:** one session, small.

---

### What this plan did not cover

- I did not run or build anything. Three statements need a build or a written journal to confirm:
  - whether `isOneARunRecords` is serialized (C-1);
  - the exact read leniency of today's enum converter (C-1);
  - the allocation cost of a per-report `Outcome` (C-3).
- I did not run the dependency-graph script after the C-6 target; that cycle result is [inferred].
- I did not read `samples/`. None of these items changes the public API that the samples use, apart from the C-5 additions and the C-9 removal.

### Track summary

| Item | Structure-only / breaking | StepCore surface? | Depends on |
|---|---|---|---|
| C-1 Journal names pinned | Structure-only (`isOneARunRecords` removed first by B-0) | No | T-1 |
| C-2 One rule for kept lines | Structure-only | No (if `TaskSample.Keep*` and `Input.DetailKept`/`FailureReported` keep their shapes) | none |
| C-3 Outcome owned by the task instance | Structure-only | **Yes**: rename `TaskOutcome` → `BodyEnding` in 10 `StepCoreEffectTests` tests and the `SlotTryTests` helper | C-2 |
| C-4 One home for a checkpoint | Structure-only | No | none (land after C-3) |
| C-5 Why Dagline stopped a run | Public API addition (non-breaking) | No | T-8 |
| C-6 Read model free of engine internals | Structure-only | No | C-3 |
| C-7 Grace period with its effect | Structure-only | No | none |
| C-8 Pure StepCore, residue gone | Structure-only | No | none |
| C-9 Remove `JournalWriteException.Snapshot` | Breaking (optional) | No | none (site moves if C-4 is in) |

## 10. Breaking changes

| Change | What breaks | Who is affected | What it buys | Migration | Tests adapted | Non-breaking alternative rejected |
|---|---|---|---|---|---|---|
| C-9: remove `JournalWriteException.Snapshot` (optional) | A public property, shipped | A consumer that reads the snapshot from a failed checkpoint save. None in this repository; nothing in `src/` reads it | One fewer thing that looks like the run still throws this exception. Since #139 the run's result carries the snapshot | Read `run.Current`, or the result's snapshot, instead | `FailedJournalWriteTests.cs:320`: delete the one assertion | Keep it and document it as the snapshot at the time of the failed save. Rejected only weakly: this item is optional, and keeping it is acceptable |

No change touches persisted data. C-1 is meant to change no byte of any journal. T-1's fixtures prove only that reading is unchanged, since a
read cannot see a field that is only written (that is how `isOneARunRecords` passed the existing tests). So C-1 is also verified by diffing the lines
that T-1's throwaway generator writes before and after the change. C-5 only adds public members.

## 11. Proposed documentation updates (drafts, not applied)

### ADRs
- **ADR 0017: The journal's names are written in code.** Every entry property and every stored enum value carries an explicit name, so renaming a C#
  member cannot change the file. The version 1 fixtures beside the tests cover every entry kind and every ending, and a new entry kind or field gets a
  fixture in the same change. Considered: relying on names taken from members, with the policy in a comment (today; one rename away from a silent
  break); and a hand-written serialiser (more code for the same guarantee). Consequence: `JournalLine` in TestSupport stays the only test code that
  knows the line format.
- **Amend ADR 0015:**
  - rule 2 lists the effects as they are (9, including closing the journal, and answering a save as one effect whose answer the core decides);
  - a consequence: a task's checkpoint and its outcome have one home, the task's record in the core, and the loop keeps no copy.
- **Amend ADR 0010:**
  - rule 3, consequence: the reason Dagline stopped a run is on the snapshot; reporters never infer it from who asked;
  - decision 6: "an event, with the snapshot handed with it, carries everything needed to print a line about it; the live snapshot may be ahead, and is not for explaining an event".
- **Amend ADR 0014** (decision 2, in the B-3 PR): `ConsoleStop` escalates one step from where the run is. A press drains a run that has no drain applied and stops one that has; SIGTERM always stops.
- **`DaglineException` doc** (decision 5, in D-1): the base of every exception for a failure Dagline detects; usage errors throw the standard .NET exception for the mistake; `ReportedFailureException` is a task's own signal, which the run catches.

### Glossary additions and corrections (GLOSSARY.md style)
- **Set aside**: Said of an earlier success that a continuing run will not keep, because something the task is *after* is not itself an earlier
  success. The task runs again. _Avoid_: Invalidated, reset
- **Input**: Something posted to a run's inbox for the loop to apply: a task's kept report, a body's end, a drain, a stop, a timer, a write's result.
  _Avoid_: Message, command, request. Also remove "input" from the _Avoid_ line of **Dependency**, or reword that line as "data input".
- **Effect**: One thing the step core asks the loop to do for an input: record entries, publish an event, start a body, signal the tasks, start the
  grace period, answer a checkpoint save, close the journal, end the run. _Avoid_: Action, command
- **Sample**: The latest progress of a running task, and its counts beyond the kept, which the task overwrites in a place of its own and whoever
  builds a snapshot reads. _Avoid_: Cache, buffer
- **Kept**: Said of the first 100 warnings or detail lines of a task, which its outcome holds. The rest are counted and not kept.
  _Avoid_: Retained, stored
- **Let go**: What the run does with a task still running at the grace end: it records the task as cancelled and ignores whatever the task does next.
  _Avoid_: Abandon, release. Use **Dropped** for reporters, and plain words for disposing a timer.
- **Never reached**: Said of a task still pending or ready when a run ended early. It is not settled. _Avoid_: Skipped, not run
- **Died**: Said of a journal's latest run when it has no end entry and no live holder. _Avoid_: Crashed, aborted
- Correct **Cancelled**: "...or was let go at the grace end" in place of "left behind when the run stopped waiting for it". Correct the outcome
  message at `TaskOutcome.cs:27` to match.

### Conventions section for AGENTS.md (draft)
```markdown
## Architecture conventions

Module map (src/Dagline, one public namespace; internal code by folder):
Graph (building, validation) · Rules (pure answers over the closed sets and the graph) · Engine (`Loop/`: step core, loop, inbox, host) ·
Task side (TaskContext, the task's sample) · Task record (TaskInstance and its Outcome) · Journal (file, codec, fold, listing) ·
Read model (Snapshot, events, reporter contract, the one snapshot builder) · Plain text · Console stop.

Where new code goes:
- A new kind of task report: one input kind, one method on TaskContext, one field on Outcome. Kept lines use KeptLines. Nothing copies outcome fields
  by hand.
- A new run option: RunOptions, validated in RunSettings.From, read by the step core. A default is defined once, on the option.
- A new rule over statuses, kinds or outcomes: one member on the type that owns the set (NodeStatusRules, DependencyKindRules,
  RunOutcomeExtensions). Never a second switch.
- Anything a reporter must not infer: a snapshot member, decided by a rule the core owns. Wording stays in each reporter.
- A journal field or entry kind: an explicit JSON name, plus a version 1 fixture covering it, in the same change.
- The read model never references TaskInstance, Slots, the loop's types or the task's sample.

Tests:
- Order-dependent behaviour (drain, stop, grace period, limits, max running tasks, reporter lag, mid-run reads): one ScriptedRun, run once.
- Everything else: a whole run through the public API.
- Journals: QuickJournal unless durability is the subject. Durability tests are [NotInParallel(DiskHeavy.Key)].
- Observe with RecordingReporter (with its optional hold); hold bodies with the shared held body; no private reporter that duplicates one.
- A helper used by one project lives there. TestSupport is for helpers both test projects use.
```
Also fix in AGENTS.md: TestSupport no longer holds a "scripted driver" (it moved to `Dagline.Testing.ScriptedRun`).

## 12. Deliberately left alone

- **Per-entry detail in the two summaries** (decision 1). These stay with each reporter as presentation: a cancelled task's settle and run times, a blocked group's task count, and where the journal error's message appears.
- **The two progress overlays** (`SnapshotTaker.LayProgressOver`, `CurrentSnapshot.LayProgressOver`). They implement ADR 0015's two different rules:
  one sample per step for event snapshots, the latest sample on a read.
- **`TaskInstance.StayReady`**. The Running status it undoes is never published, because a start is published only after its write lands.
- **`Continuation.KeepRule` vs `NodeSnapshot.IsEarlierSuccess`** on empty groups. They answer different questions (the *after* rule against an
  earlier-success marker).
- **`LineBreaks.OneLine` and its copy `DisplayText.OneLine`**. It is one line, and the package boundary (public API only) costs more to cross than
  the copy. The same holds for Spectre's own duration and plural formats: wording stays per reporter.
- **`StepCoreEffectTests`, `SlotTryTests` and their `InternalsVisibleTo`**. They are sanctioned, and they pin what no whole run can show.
- **The plain-text wording assertions** (36 tests on exact lines, 31 on the whole output). Wording is their subject.
- **`RunResult` / `Run.Result`**, although "Result" is an _Avoid_ term for Outcome. It is the .NET convention for an awaited value, and renaming it
  would break every consumer for no structural gain.
- **The `Cap` journal field**. The name is fixed by the format.
- **`RunOptions` null checks in `init` setters, beside aggregated checks at start**. "Fail at the boundary" wants the first; the aggregated problems
  want the second.
- **`TaskContext` as a thin facade over `LoopTaskRun`**. It is the public API, and most of its lines are documentation.
- **The 12 typed forwarders on `TaskNode`/`GroupNode`**. Fluent calls need them.
- **The internal `IRunHost` implementations** (`ThreadPoolHost`, `ManualHost`). They are the seam ADR 0015 names.
- **Dropped on 2026-11-28, so not re-proposed**:
  - the `Inbox.Wake` fence skip;
  - treating a write skipped after a failure as failed;
  - a closed journal enum for the end outcome (C-1 pins the names of existing values, which is different);
  - merging `StepCore._running` with `SnapshotTaker._sampled`;
  - batched journal flushes.

**Models for the rest:**
- `JournalFold`: pure, shared by continue and listing.
- The single catch-all around a body (`RunLoop.cs:322`).
- `EndIfDone`, the single site that decides the run outcome.
- `RollUp`'s incremental counts.
- Spectre's split between frame building and the terminal.
- `Display`'s single lock.
- The one composition root in `Run.Start`.

## 13. Decisions and bugs

### Decisions on the open questions (settled with the maintainer, 2026-11-29)
The review left six open questions. All six are now decided, and each decision has a home in the plan.

| # | Question | Decision | Lands in |
|---|---|---|---|
| 1 | Summary parity (#60): the display and plain-text summaries differ in 4 places | Keep #60, read as "the same items and facts". The core's model holds every fact, both reporters read the same data, and each formats it as it pleases. Two differences are content and are bugs: plain text leaves out the tasks not reached, and the display leaves out a cancelled task's last progress. The rest are presentation and stay with each reporter: a cancelled task's settle and run times, a blocked group's task count, and where the journal error's message appears | B-1, B-2, C-5; section 12 |
| 2 | Ctrl+C after the app's own drain | A press escalates one step from where the run is. `ConsoleStop` reads the run's snapshot: with no drain applied, a press drains; with a drain applied, it stops. SIGTERM always stops. ADR 0014 gains one sentence | B-3 (with the ADR sentence) |
| 3 | `InstantClock` sums concurrent delays; `ScriptedClock` takes the latest due time | Not intended. `InstantClock` moves each timer to its due time, never backwards, as `ScriptedClock` does. This is a behaviour change in a test package, with a CHANGELOG entry | B-4 |
| 4 | The display's "ready, held" during a drain or stop | Hide "N ready, held" once a drain or a stop is applied. The stop banner already says nothing new starts | B-5 |
| 5 | `DaglineException`'s doc claims too much | Fix the doc, not the hierarchy. It becomes the base of every exception for a failure Dagline detects. Usage errors throw the standard .NET exception for the mistake (`ArgumentException`, `InvalidOperationException`, `FormatException`, `KeyNotFoundException`). `ReportedFailureException` is a task's own signal, which the run catches. `ClockGuardException` stays outside it, since it flags a mistake in the test | D-1 |
| 6 | ADR 0010's "an event carries everything needed to print a line" | Amend the wording, change no code: "an event, with the snapshot handed with it, carries everything needed to print a line about it; the live snapshot may be ahead, and is not for explaining an event" | D-2 |

### Suspected bugs (each to be filed and fixed on its own, never inside a refactor)
- **Journal: a computed property is written into every run-end line** (found while drafting C-1; inferred from the serializer settings, not run). `RunEndedEntry.IsOneARunRecords` (`src/Dagline/JournalEntry.cs:121`) is a public get-only property with no `[JsonIgnore]`, added in e400198 after v0.1.0. `JournalJson` serializes public properties, so every run end written by `main` since then most likely carries `"isOneARunRecords":true`. It is unreleased. Fix it (`[JsonIgnore]` or a method) before the next release and **before T-1**, or T-1's fixtures freeze the field into the format.
- **Display: alternate screen not restored** (inferred). If the token is already cancelled when the display registers on it, the alternate screen is
  entered and never left (04-s7).
- **Harness: planted checkpoint lost** (inferred). `TaskHarness` loses the planted checkpoint for later runs when the first run's token is already
  cancelled (`TaskHarness.cs:239,307`).
- **Undisposed token sources.** Two `CancellationTokenSource`s are never disposed (`HostedDelivery.cs:110`, `RunLoop.cs:40`).
- **Reader asymmetry.** The journal reader accepts a settle line with any status, but rejects a run end with the Unrecorded outcome (04-s5).
- **Stale text:**
  - `samples/Dagline.Samples.Batch/README.md:69` says one Ctrl+C stops and cancels the waiting tasks; it now drains;
  - the same README at `:36` gives code 2 as "stopped" and omits drained;
  - `samples/Dagline.Samples.Basic/Program.cs:52` leaves out exit code 3;
  - the checklists of open #69 and #79 describe the Ctrl+C behaviour from before ADR 0014;
  - the docs for `RunConfigurationException` and `Runner.Start` leave out the reporter-wait check;
  - AGENTS.md still names a "scripted driver" in TestSupport.

### Not covered
- No test was run and nothing was built: every flakiness and runtime claim comes from reading.
- `WorkingPane`, `WaitingPane` and `TaskLine` were read only for names.
- No second process was run against a held journal.
- Issues #4–#31 were read only through #3's summaries.
- Mutation scores: no mutation tooling is configured.
