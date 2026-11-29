# 02a: The engine half of `tests/Dagline.Tests`: classification and architecture

Snapshot: a checkout of `main` (e400198). Read-only; nothing built or run.

## Scope covered

34 files in `tests/Dagline.Tests/` (every file whose name has none of Journal, Checkpoint, Continue, Killed, SetAside,
GraphDiffersFromJournal, PlainText, Reporter, Snapshot, TaskCounts, TaskReport, WaitUntil, Waiting, StepCoreEffect, SlotTry, Stop),
**plus `ConsoleStopTests.cs`**, which contains "Stop" but was listed explicitly in my task, so I included it:

ArgumentTests, BlockingTests, BuildProblemTests, ConsoleStopTests, DependencyTests, DrainTests, EndingEarlyTests, FailureSummaryTests,
FailureTests, GracePeriodTests, GraphTests, GroupSettledTests, GroupTests, HeldTaskOrderTests, LimitTests, LimitUseTests,
MaxRunningTasksTests, MessageAndDetailTests, NodePathTests, NodeStatusTests, PackageTests, ProgressTests, ReportedFailureTests,
RunConfigurationTests, RunLoopTests, RunOutcomeTests, RunTests, RunTimeTests, SchedulingTests, SingleUseTests, StatusOfTests,
StepOrderTests, TaskContextTests, WarningTests.

I read every one of these files in full [verified]. I also read the `tests/Dagline.TestSupport` helpers they use: RecordingReporter,
PausedBody, StoppedBody, EventLine, CountsByStatus, PausedReporter and QuickJournal.

## How I searched

- I counted tests with `grep -c '\[Test\]'` and cases with `grep -c '\[Arguments('` per file. I listed test methods with
  `grep -n -E '^\s+public (async Task|void) '`, and the line numbers below are those signature lines, file-relative.
- I classified levels with an awk pass over each `[Test]` body. A body is "scripted" if it uses `ScriptedRun` or the
  `StartedWithATaskRunning` helper, and "pool" if it uses `Runner.RunAsync` or `Runner.Start` for a whole run. I then hand-corrected
  two artifacts of that pass (see Levels).
- I counted helpers by occurrences of `new RecordingReporter`, `new PausedBody`, `new StoppedBody`, `ByStatus()`,
  `TemporaryDirectory`, `QuickJournal`, `Journal.New|Continue`, `FakeTimeProvider`, `ConsolePresses`, `EventLine`, `JournalEntries`
  and `InstantClock`.
- I looked for real-time and flakiness signs by grepping for `Task.Delay|Thread.Sleep|ManualResetEvent|[Timeout|GC.Collect|UnobservedTaskException|Task.Run|repeat|NotInParallel|WaitAsync`.
- For internals, I took the names of the 69 top-level `internal` types in `src/Dagline` and grepped for them in scope. Only a false
  hit came back: `Arguments`, TUnit's attribute. A name grep for internal *members* is too noisy to settle that question, because the
  names collide with public ones such as `Body` and `Limits`.

## Classification rules (applied uniformly)

- **Intent**: the test asserts on a whole run's events and snapshots, on public API return values or exceptions, or on a value type
  (`NodePath`, the enum extensions) directly.
- **`reporter.Lines` is not coupling.** Its text comes from `EventLine` in TestSupport, a test-owned projection of public events,
  so full-list `Lines.ShouldBe([...])` assertions count as intent. They do pin the event order of incidental ties, such as two ready
  tasks started in declaration order, but the event order is the seam the standards name.
- **Exact production wording counts as intent where the wording is the user-facing subject.** Counts are given here so that the
  orchestrator can move these tests to another bucket if it judges otherwise:
  - BuildProblemTests: 19 of 22 tests assert exact `GraphProblem.Message` text. The 3 that do not are at lines 135, 337 and 353.
  - RunConfigurationTests: 4 of 7 assert the exact exception lines (8, 45, 71, 90); 2 use `ShouldContain` (140, 151).
  - GracePeriodTests 114 and 136 assert the exact message, including the unrelated `MaxRunningTasks is 0` line.
  - The fixed message "still running when the run stopped waiting" is asserted in 4 tests: GracePeriodTests 24, 179 and 210, and
    EndingEarlyTests 173 (line 209).
  - FailureTests 135, 167 and 184 assert full type names as messages.
- **`ParamName` assertions count as intent.** There are 50 across 7 files: ArgumentTests 27, SingleUseTests 7, StatusOfTests 6,
  MessageAndDetailTests 4, ReportedFailureTests 3, ProgressTests 2 and ConsoleStopTests 1 [verified grep].
- **Structure-coupled**: the test asserts a call count or the identity of an object, which a behaviour-preserving change to the
  implementation could alter, or it inspects non-public members by reflection.
- **Duplicates**: only the redundant member of each group is counted. The member kept as the reference stays in Intent.
- **No-value**: none found. The closest candidates are GraphTests 52 (an empty builder gives an empty list) and ArgumentTests 36/45
  (the defaults). Each asserts a documented public contract, so I kept them as intent.

## Counts

| File | Tests | Param (cases) | Intent | Structure | Dup | No-value |
|---|---|---|---|---|---|---|
| ArgumentTests | 11 | 0 | 11 | | | |
| BlockingTests | 11 | 0 | 11 | | | |
| BuildProblemTests | 22 | 1 (4) | 22 | | | |
| ConsoleStopTests | 10 | 0 | 10 | | | |
| DependencyTests | 7 | 0 | 7 | | | |
| DrainTests | 7 | 0 | 6 | | 1 | |
| EndingEarlyTests | 11 | 0 | 10 | | 1 | |
| FailureSummaryTests | 4 | 0 | 4 | | | |
| FailureTests | 10 | 0 | 10 | | | |
| GracePeriodTests | 13 | 3 (6) | 12 | | 1 | |
| GraphTests | 5 | 0 | 5 | | | |
| GroupSettledTests | 4 | 0 | 4 | | | |
| GroupTests | 6 | 0 | 6 | | | |
| HeldTaskOrderTests | 3 | 1 (2) | 2 | | 1 | |
| LimitTests | 6 | 1 (3) | 6 | | | |
| LimitUseTests | 5 | 0 | 5 | | | |
| MaxRunningTasksTests | 4 | 0 | 3 | | 1 | |
| MessageAndDetailTests | 5 | 0 | 5 | | | |
| NodePathTests | 14 | 2 (14) | 11 | | 3 | |
| NodeStatusTests | 1 | 1 (7) | 1 | | | |
| PackageTests | 2 | 1 (3) | 1 | 1 | | |
| ProgressTests | 7 | 0 | 6 | 1 | | |
| ReportedFailureTests | 6 | 0 | 6 | | | |
| RunConfigurationTests | 7 | 2 (4) | 7 | | | |
| RunLoopTests | 15 | 0 | 12 | 2 | 1 | |
| RunOutcomeTests | 2 | 1 (4) | 2 | | | |
| RunTests | 8 | 0 | 5 | | 3 | |
| RunTimeTests | 2 | 0 | 1 | 1 | | |
| SchedulingTests | 1 | 0 | 1 | | | |
| SingleUseTests | 7 | 0 | 7 | | | |
| StatusOfTests | 2 | 0 | 2 | | | |
| StepOrderTests | 2 | 0 | 2 | | | |
| TaskContextTests | 4 | 0 | 4 | | | |
| WarningTests | 6 | 0 | 6 | | | |
| **Total (34 files)** | **230** | **13 (47)** | **213** | **5** | **12** | **0** |

### Structure-coupled (5) [verified]

- RunLoopTests 70, `The_loop_reads_the_clock_once_for_each_input...`: `clock.Reads.ShouldBe(5)` at line 79 is a call count on a
  private `CountingClock`. The per-event times it also asserts (lines 81-87) carry an intent reading, "events of one step share one
  time", but the count does not.
- RunLoopTests 91, `The_message_detail_lines_and_a_reported_failure_leave_the_clock_alone...`: `clock.Reads` deltas at lines
  118-134. These are call counts.
- RunTimeTests 55, `A_report_that_is_never_an_event_does_not_read_the_clock`: the same property, measured with
  `FakeTimeProvider.AutoAdvanceAmount` (line 58). It overlaps RunLoopTests 91 on message, detail and Fail. It adds progress, so I did
  not count it as a duplicate.
- ProgressTests 162, `Progress_leaves_every_group_above_its_task_as_it_was`: `ShouldBeSameAs` on group `NodeSnapshot`s across two
  `Current` reads (lines 182-183). This holds only because `CurrentSnapshot.LayProgressOver` reuses unchanged instances
  (`src/Dagline/Loop/CurrentSnapshot.cs`). The value assertions at lines 184-185 carry the intent.
- PackageTests 36, `A_closed_abstract_type_has_an_abstract_member...`: reflection with `BindingFlags.NonPublic` over `RunEvent`,
  `Journal` and `Node` (line 26). It checks *how* the hierarchy is closed, not that it is closed. Its intent ("outside code cannot
  derive") cannot be asserted at compile time from a test, which is presumably why it is written this way [inferred].

Related coupling that I left in Intent, because the count is a precondition of the test rather than its subject:
- `clock.TimersMade.ShouldBe(1)` in RunLoopTests 319, 341 and 359 (lines 330, 348, 371).
- `PumpBodies()`/`PumpLoop()` return values in RunLoopTests 48 (lines 60, 64) and EndingEarlyTests 249 (line 266). These are
  `Dagline.Testing` public API.

### Duplicates (12): the redundant member is named first [verified unless marked]

1. RunTests 8 (chain on the pool) is the same as RunLoopTests 141 (chain on the pool), and both are subsumed by RunLoopTests 153,
   which asserts the scripted lines equal `_chainLines` and the pool events and snapshots equal the scripted ones. Counted: RunTests 8
   and RunLoopTests 141.
2. EndingEarlyTests 77, `A_drain_before_a_body_s_end_starts_nothing_more_and_tells_no_task`, is a subset of DrainTests 13 (a drain
   lets the running tasks finish unsignalled and starts nothing new).
3. DrainTests 64 (a drain in which every running task succeeds is complete) is the same condition as EndingEarlyTests 106: one
   running task at the drain, nothing else queued, outcome complete.
4. GracePeriodTests 89, `The_snapshot_carries_the_grace_period_and_the_deadline`, runs on the pool with a fake clock and is covered
   by the scripted EndingEarlyTests 16, 173 and 213, which assert the same `Stop` facts tuple and deadline.
5. RunTests 186, `Options_that_do_not_fit_the_graph_throw_at_the_start_before_any_task_starts`, has `MaxRunningTasks = 0`. It is
   covered by RunConfigurationTests 71 and 8 (body never ran). `MaxRunningTasks = 0` is thrown in 5 in-scope tests: RunTests 186,
   RunConfigurationTests 90, GracePeriodTests 114 and 136, and DrainTests 184. DrainTests 184 adds a condition (the token is
   already cancelled) and the GracePeriod pair uses it only to show accumulation, so only RunTests 186 is counted.
6. MaxRunningTasksTests 114 (max of 1, one at a time in declaration order) is subsumed by the scripted MaxRunningTasksTests 9. Test 9
   asserts at every step that exactly the first N bodies in declaration order have started.
7. HeldTaskOrderTests 108 (a limit on a group holds back the tasks beneath it as one on each task does) is covered by LimitTests 50
   (a group limit at any depth) together with LimitTests 102 (a task holds its own and its ancestors' limits).
8. RunTests 65 (unrelated tasks all become ready, then start in declaration order) shows the same event shape as GraphTests 8 (lines
   22-31) and StepOrderTests 8.
9. NodePathTests 25 (Parent, null at the root) is subsumed by NodePathTests 108 (`Parent_walks_up_to_the_root`).
10. NodePathTests 141 (the path of a root task is its segment) is subsumed by NodePathTests 121.
11. NodePathTests 13 (a segment may use letters, digits, `.`, `_`, `-`) is subsumed by NodePathTests 63 (every allowed character,
    alone and inside a path).

Overlaps that each add a condition, so are not counted:
- NodePathTests 56 and 101 share rejected shapes, such as a leading or trailing slash and a space in a segment, and 74 covers the
  white space cases.
- DrainTests 151, EndingEarlyTests 134 and ConsoleStopTests 54 each assert "drain requested" before "stop requested".
- "Defaults to sixteen" is asserted twice: ArgumentTests 45 (line 49) and LimitUseTests 153 (line 162).
- LimitTests 209, HeldTaskOrderTests 12 and LimitUseTests 12 all show a held task staying ready while a later task starts.
- Line-break normalisation is tested four times, through four entry points: FailureTests 80, MessageAndDetailTests 32,
  ReportedFailureTests 111 and WarningTests 78.
- One duplicate crosses the scope boundary: EndingEarlyTests 329 (a token cancelled before the call) against StopTests 13
  (`A_token_cancelled_before_the_run_starts_starts_nothing_and_the_run_is_stopped`) [inferred; I read that test's name only].

## Architecture of the suite (in scope)

### Organisation

- **File names track glossary terms for about half the capabilities [verified against `GLOSSARY.md` headings]:** Graph, Path
  (NodePathTests), Group, Dependency, Blocked (BlockingTests), Limit, Max running tasks, Held (HeldTaskOrderTests), Warning, Reported
  failure, Unexpected failure (FailureTests), Run, Step (StepOrderTests), Drain, Grace period, Run outcome, Progress, Scripted run and
  Host (RunLoopTests).
- **Names that are not glossary terms:** ArgumentTests, BuildProblemTests, EndingEarlyTests, SingleUseTests, PackageTests,
  RunConfigurationTests, RunTimeTests, StatusOfTests (an API name), TaskContextTests, MessageAndDetailTests, FailureSummaryTests
  (about `Snapshot.Failed`/`Blocked`; the glossary's "Summary" is the display's) and GroupSettledTests (an event name).
- `SchedulingTests` (1 test, about the host starting bodies) uses a word the glossary lists under _Avoid_ for **Host**. The glossary
  also has a `### Scheduling` heading, so the term is ambiguous.
- **Some capabilities are spread over several files:**

  | Capability | Files |
  |---|---|
  | Drain | DrainTests, EndingEarlyTests, ConsoleStopTests |
  | Stop and grace period | GracePeriodTests, EndingEarlyTests, RunLoopTests 319/359 (grace timer), DrainTests 151, plus StopTests out of scope |
  | Limits and max running tasks | LimitTests, LimitUseTests, HeldTaskOrderTests, MaxRunningTasksTests, GroupTests 68, RunConfigurationTests, ArgumentTests 45/54 |
  | Run options validation | RunConfigurationTests, GracePeriodTests 114/136, DrainTests 184, RunTests 186 |
  | Roll-up | GroupTests, BlockingTests 263, GroupSettledTests |
  | Null-argument checks | ArgumentTests, SingleUseTests, MessageAndDetailTests, ReportedFailureTests, ProgressTests, StatusOfTests, ConsoleStopTests |
  | The clock | RunTimeTests, RunLoopTests 70/91, TaskContextTests 10/33 |

- EndingEarlyTests has a class comment naming ADR 0014/0015. It sits beside DrainTests and GracePeriodTests, whose comments cross-refer
  to it, so finding "the" drain test means reading three files.
- RunLoopTests 48 asserts the inbox semantics of `ScriptedRun`'s `PumpBodies`/`PumpLoop`, which is `Dagline.Testing` behaviour. It
  lives in the core's test project.

### Levels (whole-run host per test) [verified by awk pass, hand-corrected]

| Level | Tests | Share |
|---|---|---|
| Scripted (`ScriptedRun`) | 48 | 21% |
| Pool (`Runner.RunAsync`/`Start`) | 105 | 46% |
| Both, comparing the hosts | 4 (RunLoopTests 153, 168, 190, 235) | 2% |
| No run: builder, value types, option rejection | 73 | 32% |

The awk pass gave 106 pool tests, 5 both and 71 no-run. I hand-corrected it:
- ConsoleStopTests is 8 scripted, 1 pool (130) and 1 no-run (124). Its "both" was an artifact of the helper's signature line being
  read into the last test.
- ArgumentTests has 2 whole runs (107, 125), not 3.

**Against the standards' rule** (`CODING_STANDARDS.md` _Tests_: a test of a drain, a stop, the grace period, a limit or the max
running tasks is one scripted run):
- HeldTaskOrderTests: 3 of 3 run on the pool.
- LimitUseTests: 5 of 5 run on the pool. Three of them (12, 60, 92) are about slot use, and the other two (131, 153) only read the
  final snapshot.
- MaxRunningTasksTests: 3 of 4 run on the pool (42, 82, 114).
- LimitTests: 2 of 6 run on the pool (102, 209).
- GroupTests 68 runs on the pool with `MaxRunningTasks = 1`.
- GracePeriodTests: 3 pool tests (89, 156, 297). Its class comment (lines 7-11) says "Two are about the real host"; 156 and 297 carry
  that justification and 89 does not.
- EndingEarlyTests 305 and 329 run on the pool on purpose; the test names say "on the thread pool".

So 14 limit, max-running and stop tests run on the pool. They control order by releasing `PausedBody`s one at a time and say so in
comments (HeldTaskOrderTests lines 14, 56, 110; LimitTests 211; MaxRunningTasksTests 44, 84, 116; LimitUseTests 7-9), which leaves
two competing styles for the same kind of test.

**Mid-run reads on the pool:**
- 19 tests read `(await reporter.Source).Current` after `await body.Started`: Blocking 3, Dependency 3, FailureSummary 2, Group 4,
  Limit 1, LimitUse 1, Progress 5.
- **7 tests add a sentinel task to the graph under test** only to learn that an upstream has settled. The sentinels are
  `"load-settled"` (BlockingTests 16, 87, 151, 179), `"prepare-settled"` (DependencyTests 229) and `"verify-settled"`
  (FailureSummaryTests 22, 67). A scripted run would say this with `Pump()`, so these are a third style of ordering [verified lines].

### Setup and helpers

TestSupport usage, as occurrences in scope [verified grep]:

| Helper | Occurrences | Files |
|---|---|---|
| `new RecordingReporter` | about 110 | 24 |
| `new PausedBody` | about 91 | 18 (some lines make many through `Enumerable.Select`) |
| `new StoppedBody` | 5 | 2 (DrainTests, GracePeriodTests) |
| `ByStatus()` | 14 | 4 (Blocking, GroupSettled, Group, RunLoop) |
| `ConsolePresses` | 8 | ConsoleStopTests only |
| `TemporaryDirectory` | 12 | DrainTests 1, RunLoopTests 11 |
| `QuickJournal` | 2 | DrainTests only |
| `JournalEntries` | 2 | RunLoopTests |
| `EventLine.Describe` direct | | RunLoopTests, RunTimeTests |
| `PausedReporter` | 0 | (used only in ReporterTests, out of scope) |
| `InstantClock` (`Dagline.Testing`) | 0 | |

- **Private doubles duplicate shared ones.** RunLoopTests `HeldReporter` (line 459) is the same idea as TestSupport's
  `PausedReporter`: it records the event, then awaits a release. RunLoopTests `CountingClock` (line 431) is one of three ways the
  scope makes or moves time. The other two are `FakeTimeProvider` passed in options and moved with `clock.Advance`, which 7 files do,
  and `ScriptedRun.Advance`, which only GracePeriodTests 24 does (lines 39, 43). EndingEarlyTests 173 and 213 move a
  `FakeTimeProvider` given in the options of a scripted run instead.
- **Local helpers share names across files.** `Chain()` builds different graphs in EndingEarlyTests (prepare then load) and
  RunLoopTests (prepare, load, publish). `Options()`/`TwoLimitsOptions()` and `StartedWithATaskRunning()` are local builders.
- **Counts dictionaries come in two styles:** `GroupTests.Counts(...)` against inline seven-entry dictionaries (BlockingTests line 201,
  GroupSettledTests line 74).
- Arrange code repeats across files (`new GraphBuilder()`, a `Task(...)` chain, then `new RunOptions { Journal = Journal.None, ... }`).
  The standards endorse this ("Repetition in tests"). `Journal = Journal.None` appears in nearly every run.

### Mocking

- No mocking library is used.
- The test doubles are hand-written:
  - in TestSupport: PausedBody, StoppedBody and RecordingReporter;
  - in RunLoopTests: CountingClock, a timer that throws when disposed, ContinuingReporter and HeldReporter;
  - in FailureTests: exceptions whose members throw.
- `FakeTimeProvider` is the only third-party fake.

### Naming

- Test names are long behavioural sentences in glossary vocabulary, consistently, in all 34 files.
- I found none of the glossary's _Avoid_ terms in the test names in scope. I checked them by eye, not exhaustively by grep [inferred].

### Speed and real resources [verified]

- No `Task.Delay` on the real clock, and no `Thread.Sleep`. TaskContextTests 33 uses `Task.Delay` on a `FakeTimeProvider`.
- **Real disk without `QuickJournal`.** RunLoopTests 168, 190, 235, 270 and 305 open journals with `Journal.New`/`Journal.Continue`
  directly (lines 177, 179, 202, 219, 221, 256, 258, 274, 309, 418). These default to `JournalDurability.FlushedToDisk`
  (`src/Dagline/Journal.cs:61,113`). That breaks the rule that a journal test not about durability uses `QuickJournal`, and these
  tests compare hosts, not durability. DrainTests 99 does use `QuickJournal`.
- **Repeat loop.** TaskContextTests 51 runs a whole run 50 times, each with 4 `Task.Run` threads. It is the permitted thread-safety
  exception and is documented in its comment.
- **Large inputs.** BuildProblemTests 353 builds a 20,000-task chain, a guard on recursion depth [inferred purpose].
  NodePathTests 74 loops over about 130 characters times 5 shapes.
- **Real blocking waits, bounded at 30 seconds:**
  - SchedulingTests 6: `ManualResetEventSlim.Wait(30 s)` inside a body.
  - GracePeriodTests 297: a token callback blocks for up to 30 s.

  Both end at once in a passing run.

### Flakiness risks

- **GracePeriodTests 327** subscribes to the process-global `TaskScheduler.UnobservedTaskException`, then calls `GC.Collect()` and
  `WaitForPendingFinalizers()` (lines 330-341). It has no `[NotInParallel]`, so an unobserved exception from any other test running
  in the same process at that moment fails it [inferred risk; mechanism verified].
- **FailureTests 135, 167, 184** state `[Timeout(5_000)]`, shorter than the suite's 30 s, for whole runs on the thread pool. The
  project's memory records Windows CI timeouts under disk load [inferred risk].
- **The 19 mid-run `source.Current` reads on the pool** rely on the snapshot that shows a task running, or a cascade, being
  published before the next body is started. In `RunLoop.Apply` the effect switch handles `Publish` and `StartBody` as separate
  effects in list order (`src/Dagline/Loop/RunLoop.cs` around lines 195-200). I did not read StepCore's effect ordering, so
  "race-free" is [inferred].
- **EndingEarlyTests 305** relies on `Drain()` being posted before the stop that `await stop.CancelAsync()` triggers. The comment at
  line 317 states this, and the ordering looks sound since the cancellation callback only posts to the inbox [inferred].
- I found no `Task.Delay`- or poll-based waits, and no helper that waits for a reporter or a timer.

### Reaching internals

- **No in-scope test names an internal type** [verified: 69 top-level internal types grepped].
- ConsoleStopTests uses the documented console hook only through `ConsolePresses` (8 uses), as `CODING_STANDARDS.md` allows.
- PackageTests 36 inspects non-public members by reflection. This is not `InternalsVisibleTo`, but it does reach structure.
- I did not check use of internal *members* exhaustively (name collisions); [inferred] none beyond the console hook.

## Behaviours in scope with no intent test found

I checked each by grepping all of `tests/` unless noted otherwise.

- **One graph run concurrently (capability A5: "run many times, sequentially or concurrently").** Only the sequential
  `RunTests.One_built_graph_can_be_run_twice` (113) exists. I found no `Task.WhenAll` over runs and no "concurrent" test anywhere in
  `tests/` [verified grep].
- **A third Ctrl+C after two presses (F9: after the stop, nothing is swallowed).** ConsoleStopTests asserts "not swallowed" only after
  a SIGTERM (68) or after dispose (109). No test presses Ctrl+C three times; there are 9 `PressCtrlC` uses, all in ConsoleStopTests
  [verified].
- **Changing the `Limits` dictionary passed in options after the run has started.** ArgumentTests 125 covers this for the reporters
  list only, and I found no mutation of `Limits` in any test [verified grep].
- **One limit named on both a task and its ancestor** (E1: one slot of each limit, or two?). LimitTests 102 uses three distinct
  names, and HeldTaskOrderTests 108 names the limit on either the group or the tasks, never both. I found no such test in scope; I
  did not search other folders for this case [verified in scope only].
- **A drain asked for after a stop**, as a test of its own. EndingEarlyTests 134 calls `Drain()` after `Stop()` inside a larger
  script, and that is the only coverage.
- Covered elsewhere and therefore not gaps, by test names only [inferred]: cancelled versus failed roll-up, a cancellation after a
  stop, Fail winning after a stop, a run complete despite a stop (all StopTests 125-281), and `StopRequester.Dagline`
  (FailedJournalWriteTests).

## Not covered

- I did not run, build or time anything, so speed observations come from reading the code.
- The other agent's files (Journal*, Checkpoint*, Continue*, Stop*, Reporter*, Snapshot*, Waiting*, WaitUntil*, SlotTry, StepCoreEffect
  and so on) were opened only for the name greps mentioned above.
- I did not verify the effect ordering in `StepCore` behind the mid-run reads.
- I did not check the glossary _Avoid_ terms in test bodies exhaustively.
