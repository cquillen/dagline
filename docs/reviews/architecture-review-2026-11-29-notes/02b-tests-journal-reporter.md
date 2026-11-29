# 02b: The journal, reporter, snapshot and stop half of `tests/Dagline.Tests`

Snapshot: a checkout of `main` (main at e400198). Read-only review. No build and no test run, so every
flakiness observation is **[inferred]** from reading, with the mechanism stated.

## Scope: the files covered

How the scope was found: `ls tests/Dagline.Tests | grep -E 'Journal|Checkpoint|Continue|Killed|SetAside|GraphDiffersFromJournal|PlainText|Reporter|Snapshot|TaskCounts|TaskReport|WaitUntil|Waiting|StepCoreEffect|SlotTry|Stop'`,
plus `ls -R tests/Dagline.Tests/CompatibilityJournals`. `find tests/Dagline.Tests -name '*.cs'` showed no nested folders of code.
Every file below was read in full. 29 test files, 1 fixture.

| File | Lines | `[Test]` | `[Arguments]` cases |
|---|---|---|---|
| CheckpointSaveTests.cs | 280 | 8 | 0 |
| CheckpointTests.cs | 415 | 15 | 2 (1 test) |
| ConsoleStopTests.cs | 157 | 10 | 0 |
| ContinueTests.cs | 359 | 12 | 0 |
| FailedJournalWriteTests.cs | 482 | 12 | 0 |
| GraphDiffersFromJournalTests.cs | 167 | 5 | 0 |
| JournalCompatibilityTests.cs | 79 | 2 | 0 |
| JournalDeletingTests.cs | 103 | 8 | 3 (1 test) |
| JournalDurabilityTests.cs | 111 | 4 | 0 |
| JournalHoldingTests.cs | 246 | 11 | 3 (1 test) |
| JournalListingTests.cs | 436 | 19 | 2 (1 test) |
| JournalTests.cs | 150 | 8 | 17 (3 tests) |
| KilledProcessTests.cs | 279 | 4 | 4 (2 tests) |
| PlainTextJournalTests.cs | 396 | 9 | 0 |
| PlainTextReporterTests.cs | 1,058 | 27 | 9 (1 test) |
| ReporterStopTests.cs | 162 | 4 | 0 |
| ReporterTests.cs | 441 | 11 | 0 |
| ReporterWaitTests.cs | 504 | 17 | 4 (2 tests) |
| SetAsideTests.cs | 234 | 7 | 0 |
| SlotTryTests.cs | 97 | 2 | 0 |
| SnapshotAnswerTests.cs | 225 | 5 | 0 |
| SnapshotTests.cs | 178 | 7 | 0 |
| StepCoreEffectTests.cs | 430 | 13 | 0 |
| StopAndEndEventTests.cs | 34 | 2 | 0 |
| StopTests.cs | 340 | 13 | 0 |
| TaskCountsTests.cs | 388 | 8 | 0 |
| TaskReportTests.cs | 452 | 13 | 0 |
| WaitUntilAsyncTests.cs | 446 | 12 | 2 (1 test) |
| WaitingTests.cs | 371 | 10 | 0 |
| CompatibilityJournals/20261111T041200Z-fa4fa4.journal | 9 lines | – | – |
| **Total** | **~8,900** | **278** | **46 cases in 13 tests** |

Counted with `grep -c '\[Test\]'` and `grep -c '\[Arguments('` per file [verified].

Not covered: the rest of `tests/Dagline.Tests` (another agent), `tests/Dagline.Spectre.Tests`, `tests/Dagline.Testing.Tests`,
the sample's tests. I did not read `src/` beyond what a test needed (JournalEntry.cs, Journal.cs signatures, the docs of
`Run.Current`, `Snapshot`, `RunConfigurationException`, `RollUp.cs:121`).

## 1. Classification

### Rules used

- One category per test; a parameterised test is one test. Precedence when a test fits several: no-value, then
  structure-coupled, then duplicate, then intent.
- Structure-coupled: the test's central claim is bound to an internal type or an unpromised detail, so a refactor that keeps
  the behaviour breaks it. A test whose claim is intent but which has one incidental coupled line stays intent; those lines
  are listed separately under "coupled lines in intent tests".
- Duplicates: in each group one test is the keeper and counts as intent; only the others count as duplicates.
- Plain-text wording in `PlainTextReporterTests` and `PlainTextJournalTests` is the subject of those tests (the reporter's
  output is what the component is), so asserting it is intent here; see section 2 for what that costs.
- Identity (`ShouldBeSameAs`) was checked against the docs. `Snapshot`'s query lists promise "the same object as the one in
  `Nodes`" (`src/Dagline/Snapshot.cs:149-226`) [verified]; a group's counts value being shared while unchanged is said only in an
  internal comment (`src/Dagline/RollUp.cs:121`) [verified], so tests built on it are structure-coupled.
- The `RunConfigurationException` message format (heading, one dashed line per problem) is documented in
  `docs/articles/running-and-stopping.md:368-376` [verified]; the tests asserting it stay intent, with the sentence wording
  noted as a coupled line.

### Counts per file

| File | Tests | Intent | Structure-coupled | Duplicate | No-value |
|---|---|---|---|---|---|
| CheckpointSaveTests | 8 | 7 | 1 | 0 | 0 |
| CheckpointTests | 15 | 13 | 0 | 2 | 0 |
| ConsoleStopTests | 10 | 10 | 0 | 0 | 0 |
| ContinueTests | 12 | 12 | 0 | 0 | 0 |
| FailedJournalWriteTests | 12 | 11 | 0 | 1 | 0 |
| GraphDiffersFromJournalTests | 5 | 5 | 0 | 0 | 0 |
| JournalCompatibilityTests | 2 | 2 | 0 | 0 | 0 |
| JournalDeletingTests | 8 | 7 | 0 | 1 | 0 |
| JournalDurabilityTests | 4 | 4 | 0 | 0 | 0 |
| JournalHoldingTests | 11 | 11 | 0 | 0 | 0 |
| JournalListingTests | 19 | 19 | 0 | 0 | 0 |
| JournalTests | 8 | 8 | 0 | 0 | 0 |
| KilledProcessTests | 4 | 4 | 0 | 0 | 0 |
| PlainTextJournalTests | 9 | 9 | 0 | 0 | 0 |
| PlainTextReporterTests | 27 | 27 | 0 | 0 | 0 |
| ReporterStopTests | 4 | 4 | 0 | 0 | 0 |
| ReporterTests | 11 | 11 | 0 | 0 | 0 |
| ReporterWaitTests | 17 | 17 | 0 | 0 | 0 |
| SetAsideTests | 7 | 7 | 0 | 0 | 0 |
| SlotTryTests | 2 | 0 | 2 | 0 | 0 |
| SnapshotAnswerTests | 5 | 4 | 0 | 1 | 0 |
| SnapshotTests | 7 | 7 | 0 | 0 | 0 |
| StepCoreEffectTests | 13 | 0 | 13 | 0 | 0 |
| StopAndEndEventTests | 2 | 2 | 0 | 0 | 0 |
| StopTests | 13 | 13 | 0 | 0 | 0 |
| TaskCountsTests | 8 | 4 | 1 | 3 | 0 |
| TaskReportTests | 13 | 12 | 1 | 0 | 0 |
| WaitUntilAsyncTests | 12 | 12 | 0 | 0 | 0 |
| WaitingTests | 10 | 5 | 0 | 5 | 0 |
| **Total** | **278** | **247 (89%)** | **18 (6%)** | **13 (5%)** | **0** |

### Structure-coupled tests (18)

Outside the two documented exceptions [verified]:
- `CheckpointSaveTests.cs:197` `A_fault_in_the_loop_answers_the_save_...`: a `BreakingClock` with `FailAtRead = 2` (`:199`,
  `:277-278`) throws on the loop's second read of the clock. Which effect the fault lands on depends on how many times the loop
  reads the clock before taking the save, an internal call count.
- `TaskCountsTests.cs:358` `A_group_keeps_one_counts_value_while_its_counts_are_unchanged...`: asserts `Counts` reference identity
  across snapshots (`:382-384`). Promised only by an internal comment (`RollUp.cs:121`).
- `TaskReportTests.cs:430` `A_group_keeps_its_counts_value_while_only_warnings_beneath_it_change`: the same identity claim
  (`:449-450`); it also duplicates `TaskCountsTests.cs:358`.

The documented exceptions (CODING_STANDARDS "Tests", last three paragraphs) [verified]:

`SlotTryTests` (2): drives `StepCore` directly and reads `StepCore.SlotTries`. Internal symbols: `StepCore`, `RunSettings.From`,
`Input.Start`, `Input.BodyEnded`, `TaskOutcome.Succeeded`, `BuiltTask`, `Effect`, `EffectKind.Publish/StartBody`,
`core.SnapshotAfter`, `core.SlotTries`. It pins a performance intent (start cost linear, issues #81/#82) that no whole run can
show without timing. Seam: internal; intent: real, with no public equivalent.

`StepCoreEffectTests` (13): every test drives `StepCore` with `Input.*` and reads `Effect`/`EffectKind`, `JournalFold.Of`,
`HeaderEntry`, `TaskSettledEntry`, `RunStartedEntry`, `SetAsideEntry`, `TaskStartedEntry`, `RunEndedEntry`, `JournalFlush.ToDisk`,
`RunSettings`, `core.Samples`, `core.TakeSnapshot`, `core.SnapshotAfter`, `graph.TaskAt`, `graph.Tasks`. Classified
structure-coupled by seam; by content, every one pins a clause of ADR 0015 [verified against
`docs/adr/0015-...md:10-11,26,41,43`]:

| Test (line) | ADR 0015 clause pinned | Whole-run test that also pins it |
|---|---|---|
| :15 no journal: publish, then start bodies | decision 2 (ordered list) | none (order within a step) |
| :37 each write is the last effect; settles flushed, starts not | decision 2 + ADR 0009 | FailedJournalWriteTests (what follows a failed write); none for "flushed vs not" per entry |
| :77 a failure's settle writes the tasks it blocks in one write | decision 2 | none |
| :106 set-asides written with the run's start | decision 2 + ADR 0008 | SetAsideTests.cs:173, :203 |
| :137 a step's events and entries share its input's time | consequence | none |
| :170 one sample of progress per step | consequence (2026-11-28 amendment) | TaskReportTests.cs:199 (partly) |
| :200 the same across a step's writes | amendment 2026-11-28 | none |
| :230 no input but the write result while a write is under way | decision 2 | none |
| :240 report kinds: event, mark out of date, nothing after settle | decision 3 | TaskReportTests.cs:228, :360 (nothing after settle) |
| :262 first count beyond kept marks once, untimed | amendment 2026-11-28 | TaskReportTests.cs:269 (partly); also reaches `TaskSample.Kept/KeepWarning/KeepDetail`, `Input.IsTimed` |
| :291 stop: signal, grace period, then publish | decision 2 + ADR 0014 | StopTests (outcomes, not order) |
| :306 zero grace: grace end before the write of let-go tasks | decision 2 | none |
| :335 failed start write: no body, stop writes nothing | decision 2 + ADR 0015 failure rule | FailedJournalWriteTests.cs:222, :257 |

So 13 of 13 pin ADR-required order, through an internal seam; 7 of 13 have no whole-run counterpart. `:262` reaches deepest
(the task sample's own API).

### Duplicate groups (13 duplicates; keeper first)

1. `FailedJournalWriteTests.cs:370` (keeper, scripted) / `FailedJournalWriteTests.cs:150` (same end-of-run write failure, outcome kept,
   listed died, same entries, unscripted). Also rendered at `PlainTextJournalTests.cs:362` (different subject).
2. `CheckpointSaveTests.cs:89` (keeper) / `CheckpointTests.cs:301`: a save during the grace period succeeds and is handed back.
3. `CheckpointSaveTests.cs:135` (keeper) / `CheckpointTests.cs:336`: a save after the run let go of the task throws and is not handed back.
4. `JournalDeletingTests.cs:326` (keeper; asserts the throw is synchronous) / `JournalDeletingTests.cs:336`: the `Should.ThrowAsync`
   form passes for a synchronous throw too, and its three ids are a subset of `JournalTests.cs:96-105`'s for `Journal.Continue`.
5. `ContinueTests.cs:348` (keeper) / `SnapshotAnswerTests.cs:320`: no journal, no earlier successes.
6. `ContinueTests.cs:201` (keeper) / `TaskCountsTests.cs:9`: same graph shape (`shard-1/tenant-a` done, `tenant-b` mixed), same
   two-run setup, both assert earlier successes counted apart in group counts and `GroupSettled`.
7. `TaskCountsTests.cs:281` (keeper) / `TaskCountsTests.cs:322`: 100 kept warnings then one or two beyond; group counts at one and
   two levels. `:281` already checks both levels.
8. `TaskReportTests.cs:388` (keeper) / `TaskCountsTests.cs:179`: same graph (`tenant-a/poll-a`, `shard-1/poll-b`), same sequence of
   opening and closing waits, both assert group waiting counts and `IsWaiting/IsWorking`.
9. `TaskReportTests.cs:46` (keeper; overlapping scopes and a double dispose) / `WaitingTests.cs:93` (overlapping scopes) and
   `WaitingTests.cs:144` (double dispose).
10. `TaskReportTests.cs:83` (keeper) / `WaitingTests.cs:269`: a task that settles with a wait open stops waiting at the settle's time.
11. `TaskReportTests.cs:320` (keeper) / `WaitingTests.cs:173`: a waiting task stays running, holds its slot, its group running.
12. `WaitUntilAsyncTests.cs:12` (keeper) / `WaitingTests.cs:205`: progress set while waiting is in the snapshot. (`WaitUntilAsyncTests.cs:41`
    already shows the helper and a hand-written scope are marked the same.)

Overlaps that add a condition and were left as intent: `FailedJournalWriteTests.cs:94` vs `:284`; `ReporterStopTests.cs:17` vs
`ReporterWaitTests.cs:163`; `ReporterStopTests.cs:95` vs `ReporterWaitTests.cs:198`; `StopTests.cs:13` vs `:322`;
`SnapshotAnswerTests.cs:331` (snapshot says App) vs `StopAndEndEventTests.cs:170` (event says App); `JournalTests.cs:75/90/102` vs
`JournalDeletingTests.cs:326/336` (same invalid ids at three entry points: `IsValidId`, `Journal.Continue`, `DeleteAsync`).

### No-value (0)

None found. Borderline, kept as intent: `ReporterWaitTests.cs:366` (the documented 30 s default of `ReporterWait`, one line);
`StopTests.cs:42` (a never-cancelled token runs to its end).

### Coupled lines inside intent tests [verified]

- Exact exception-message wording not documented as text: `JournalHoldingTests.cs:117` (`"The journal directory '...' cannot be
  created: "`), `:137` (lock file message), `JournalListingTests.cs:434` (`"cannot be listed: "`), `ReporterWaitTests.cs:319-325`,
  `:341-345` (full sentences such as "about 49.7 days"), `SnapshotTests.cs:175` (`'publish'` in a `KeyNotFoundException` message).
- Hand edits that know the journal's JSON spelling, against the rule that `JournalLine` is the only test code that knows the line
  format: `JournalHoldingTests.cs:150` (`"\"version\":1"`), `:189-191` (rewrites line 1), `:209` (`{"entry":"taskStarted"}`),
  `JournalListingTests.cs:166` (keeps line 0), `:342` (`"\"version\":1"`), `:369` (`"\"outcome\":\"Incomplete\""`). 6 sites in 2 files.
  Writing files that are not journals (`JournalListingTests.cs:392-394`, `JournalHoldingTests.cs:166`) knows nothing of the format.
- Identity used as a proxy for "unchanged", not promised: `TaskReportTests.cs:194-195` (repeated reads of `Run.Current` are the same
  object; `Run.cs:36-43` promises only freshness), `:264-265`, `:383-384`.
- Counting loop turns of the scripted run: `TaskReportTests.cs:27`, `:132` (`PumpLoop().ShouldBe(1)` after three calls, i.e. the
  loop's batching), `:190` (`turns.ShouldBe(0)`, which is the claim of that test).
- Index/filter tricks over the plain text: `PlainTextReporterTests.cs:319-321` filters out every `" tasks: "` line and then indexes
  `lines[2]`/`lines[3]` (see section 6).

## 2. Plain-text wording (README: "may change in any release and is not for parsing")

[verified] Wording is asserted, and asserted whole: 36 tests (27 + 9) in the two files assert exact lines; 31 of them assert
the entire output (or a whole tail) with `Lines(writer).ShouldBe([...])`. No other file in scope uses `PlainTextReporter`
(`grep -l PlainTextReporter`). Blast radius of one wording change, by literal:
- `run started: ` appears on 30 lines in 2 files (22 in PlainTextReporterTests, 8 in PlainTextJournalTests).
- ` run ended: ` on 29 lines in 3 files (the third is StepCoreEffectTests, which uses `EventLine`'s own wording, not the reporter's).
- `"tasks: ` on 25 lines in 2 files.

By what each test's name states [verified]:
- A wording or layout rule (the reason to assert wording): PTR `:14`, `:88`, `:148`, `:189`, `:215`, `:273`, `:294`, `:325`, `:350`,
  `:379`, `:395`, `:432`, `:475`, `:528`, `:555`, `:603`, `:621`, `:925`; PTJ all 9. 27 tests.
- A timing, failure or concurrency rule that asserts full lines to show it: PTR `:646`, `:689`, `:724` (quiet minute, on the
  reporter's clock), `:757` (reporter reused), `:804` (blocked line before counts), `:833`, `:860` (writer fails, reporter
  dropped), `:890` (one write per event, no overlap), `:787` (null arguments; no wording). 9 tests. Of these, `:833`, `:860` and
  `:890` assert line text only to identify writes; `:646`, `:689`, `:724`, `:804` assert whole line lists where the timing claim
  needs only the presence and time of the counts line.
- Three tests are documentation examples: PTR `:14`, PTR `:88` and PTJ `:13` are the three blocks of `docs/articles/reporters.md`
  (`:361-385`, `:392-411`, `:417-430`). Diffed by reading: identical line for line, save the journal id placeholder in the third
  [verified]. The docs copy is maintained by hand: nothing links the two, so a wording change is edited in the tests and in the
  docs separately.
- The test-owned wording in `tests/Dagline.TestSupport/EventLine.cs` (`"load: pending -> ready"`), used through
  `RecordingReporter.Lines` and the private reporters, is not product output and is stable by the test project's own choice.

## 3. The journal file format (a fixed point)

[verified] Only one test file reads a journal an earlier release wrote: `JournalCompatibilityTests` (2 tests) on the 9-line
`CompatibilityJournals/20261111T041200Z-fa4fa4.journal`, copied to output by `Dagline.Tests.csproj:14`. Every other journal test
is a round trip (this release writes, this release reads), which cannot catch a change made symmetrically to writer and reader
(a renamed property, a renamed enum value): only the checked-in fixture can.

What the fixture exercises, against `src/Dagline/JournalEntry.cs:26-133`:

| Entry kind (discriminator) | In fixture | Fields / values exercised | Missing |
|---|---|---|---|
| `header` | yes | version 1, id, created, description | no-description header |
| `runStarted` | yes | time, user, machine, cap 16, limits `{}`, pathsNotInGraph 0, …Unsucceeded 0 | non-empty `limits`, non-zero path counts |
| `taskStarted` | yes (2) | path, time | – |
| `taskSettled` | yes (3) | status Succeeded, Failed, Blocked; detail, warnings, message; failure `Reported`; blockedBy | status `Cancelled`; failure `Unexpected`; `detailOmitted`/`warningsOmitted` > 0 |
| `checkpointSaved` | yes | path, time, text | – |
| `runEnded` | yes | outcome `Incomplete` | `Complete`, `Stopped` |
| `setAside` | **no** | – | the whole kind |
| `checkpointCleared` | **no** | – | the whole kind |

Also absent from the fixture: a second run in one file, a run with no `runEnded` (died), a torn last line, a byte-order mark.
6 of 8 entry kinds, 3 of 4 settled statuses, 1 of 2 failure kinds, 1 of 3 recorded outcomes.

What the two tests read back: the listing (id, created, description, runs, latest run's times/user/machine, ending, finished,
counts) and a continuation (earlier success with message/detail/warnings, the checkpoint `job-17` handed back, run 2, outcome).
Not read back from the fixture: the failed task's message/detail and `blockedBy` (both rerun), cap and limits (not surfaced). The
continuation appends current-format entries to the v1 file but nothing reads the mixed file again (no listing or third run after
`:57`).

Other format-reading tests, all round trips plus hand edits: unknown version (`JournalHoldingTests.cs:141`,
`JournalListingTests.cs:333`), unreadable line before the last (`JournalHoldingTests.cs:180`), entry missing its path (`:201`),
unknown outcome value (`JournalListingTests.cs:357`), byte-order mark (`JournalHoldingTests.cs:222`), header description with line
breaks via `JournalHeader.SetDescription` (`ContinueTests.cs:27`), cuts at every line boundary and inside every line
(`KilledProcessTests.cs:9`, `:13`, `SetAsideTests.cs:173`). No test feeds an unknown `entry` kind.

## 4. Architecture of this half of the suite

### Organisation: file names against glossary capabilities [verified]

- Mostly one capability per file and named for it: Checkpoint*, Journal{Listing,Holding,Deleting,Durability,Compatibility},
  SetAside, GraphDiffersFromJournal, KilledProcess, FailedJournalWrite, Stop, ReporterWait, WaitUntilAsync, Waiting, TaskCounts.
- Split by when they were written rather than by capability: waiting is spread over `WaitingTests`, `TaskReportTests` (6 of 13 tests
  are about waits), `TaskCountsTests` (2 of 8) and `WaitUntilAsyncTests`; duplicate groups 8-12 all fall across these files.
  Checkpoints over `CheckpointTests` (two runs, mostly unscripted) and `CheckpointSaveTests` (scripted, ADR 0015); groups 2-3.
  Earlier successes over `ContinueTests`, `TaskCountsTests:9`, `SnapshotAnswerTests:288`; set-asides over `SetAsideTests` and
  `GraphDiffersFromJournalTests:364`.
- `StopAndEndEventTests` (34 lines, 2 tests) mixes a stop fact and a run-end fact; `JournalTests` mixes creation, ids and one
  durability ordering test (`:117`). `ReporterStopTests` is about the reporter wait and the run's token, next to `ReporterWaitTests`.
- Glossary _Avoid_ terms in test names (grep of method names for the terms listed): none used for a Dagline concept. `queued`
  (ReporterTests:272, ReporterWaitTests:18,61,349) names the reporter's event queue, `finished` (ContinueTests:261,
  JournalListingTests:268) the public `JournalSummary.IsFinished`, `fault` (CheckpointSaveTests:197) a fault in Dagline itself. Test
  data names a task `job` in 27 places (`Task("job"`: WaitUntil 12, Waiting 10, TaskReport 3, PlainTextReporter 2); `job` is an _Avoid_ for Task,
  though there it stands for a job in an external system. `KilledProcessTests.cs:158` names an enum `Phase` (an _Avoid_ for Group and
  Status) for the sequence of runs.

### Levels: the same behaviour at several levels [verified]

- A failed journal write: StepCore (`StepCoreEffectTests:335`), whole run (`FailedJournalWriteTests`, 12), plain text
  (`PlainTextJournalTests:277`, `:318`, `:362`). Intended layering; inside the whole-run level, group 1 repeats.
- Set-asides written before the first task: StepCore (`:106`) and whole run twice (`SetAsideTests:173` via cuts, `:203` via copy).
- Nothing after settle: StepCore (`:240`) and whole run (`TaskReportTests:228`, `:360`, `WaitingTests:347`, `CheckpointTests:368`).
- Progress sampled per step: StepCore (`:170`, `:200`) and whole run (`TaskReportTests:199`).
- Wait events: `WaitingTests`, `TaskReportTests`, `WaitUntilAsyncTests` and `PlainTextReporterTests:925` (as text).

### Setup and the TestSupport helpers

Usage counts over the 29 files (`grep -c` of each pattern; first number is lines, then files) [verified]:

| Helper | Lines | Files | Notes |
|---|---|---|---|
| `new RecordingReporter` | 113 | 22 | the default observer |
| `new PausedBody` | 94 | 17 | |
| `new StoppedBody` | 19 | 7 | StopTests 13 |
| `new PausedReporter` | 3 | 1 | ReporterTests only |
| `QuickJournal.` | 13 | 5 | CheckpointSave 1, Checkpoint 4, FailedJournalWrite 3, JournalListing 2, PlainTextJournal 3 |
| `JournalWriteFailure.` | 15 | 2 | FailedJournalWrite 12, PlainTextJournal 3 |
| `JournalFlushes` | 5 | 2 | CheckpointSave, JournalDurability |
| `JournalEntries.` | 16 | 3 | FailedJournalWrite 10, CheckpointSave 3, JournalDurability 3 |
| `JournalLine.` | 0 | 0 | used only inside TestSupport |
| `JournalCutter` | 3 | 2 | KilledProcess, SetAside |
| `JournalHeader.` | 1 | 1 | ContinueTests |
| `new TemporaryDirectory` | 120 | 16 | |
| `ScriptedRun.Start` | 104 | 15 | |
| `Runner.RunAsync` | 211 | 23 | unscripted whole runs |
| `ConsolePresses` | 8 | 1 | ConsoleStopTests, as the standards say |
| `new FakeTimeProvider` | 81 | 14 | |
| `InstantClock` (Dagline.Testing) | 0 | 0 | exists in `src/Dagline.Testing/InstantClock.cs`, unused here |
| `EventLine.` | 8 | 5 | ReporterStop, Reporter, ReporterWait, Snapshot, StepCoreEffect |
| `CountsByStatus` (`ByStatus()`) | 4 | 2 | Snapshot 3, TaskCounts 1 |
| `DiskHeavy` | 1 | 1 | KilledProcessTests:8 |

Duplicated named helpers (repeated arrange code itself is an endorsed pattern; these are named concepts written twice) [verified]:
- `HeldReporter`: `ReporterStopTests.cs:139` and `ReporterWaitTests.cs:384` (the second adds `Throw`). Near relatives:
  `FailingReporter` (`ReporterTests.cs:354`), `BreakingWriter` (`PlainTextReporterTests.cs:974`).
- `OverlapCountingReporter` (`ReporterTests.cs:325`) and `OverlapCountingWriter` (`PlainTextReporterTests.cs:1015`): same counter.
- `Lines(StringWriter)`: `PlainTextReporterTests.cs:964` and `PlainTextJournalTests.cs:390`, identical.
- `WaitFacts`: `WaitUntilAsyncTests.cs:444` and `WaitingTests.cs:369`, identical.
- `UnreadSource`: `SlotTryTests.cs:93` and `StepCoreEffectTests.cs:426`, identical.
- The journal-file lookup `Directory.GetFiles(..., "*.journal").Single()`: 14 sites in 8 files in scope, two of them as private
  helpers (`FailedJournalWriteTests.cs:190` `TheJournalIn`, `JournalDurabilityTests.cs:260` `JournalFileIn`).
- `Options(clock, reporters)`: private in PlainTextReporter, ReporterStop, ReporterWait, FailedJournalWrite, each a little different.

Two generations of style inside single files [verified]: `FailedJournalWriteTests` tests `:18-147` use `QuickJournal` and the
scripted run's own clock; `:193-443` use `Journal.New` (flushed) and a `FakeTimeProvider`. `CheckpointTests` `:10-298` are
two-run `Runner.RunAsync` tests on flushed journals; `:301-365` are scripted on `QuickJournal`. `WaitingTests.cs` and
`TaskCountsTests.cs` have six double blank lines each between tests (e.g. `WaitingTests.cs:9-10`, `:53-54`; `TaskCountsTests.cs:86-87`),
and `WaitingTests.cs:232` declares `_runStart` between tests: traces of attributes or tests removed mechanically [inferred].

### Naming [verified]

Test names are sentences of behaviour throughout; 278 of 278 follow `Subject_does_what_when` style. Some run long
(`ReporterWaitTests.cs:140`, 135 characters). File-level XML summaries name an ADR in 5 files (CheckpointSave, FailedJournalWrite, ReporterStop, ReporterWait, TaskReport);
StopTests and StepCoreEffectTests have summaries too, without an ADR number; six of the seven say each test is one scripted run or drive the core directly.

### Speed: disk, and anything real-time

- The standards say a test on a real journal that is not about durability uses `QuickJournal` (no flush). By a per-test scan
  (awk over each `[Test]` body for `Journal.New(`/`Journal.Continue(` not preceded by `Quick` and with no durability argument,
  excluding argument-validation calls), **92 tests in 15 files open a default journal, which flushes to the disk**, against
  13 `QuickJournal` call sites in 5 files [verified count; approximate by script]. Of the 92, about 4 are about durability
  (`JournalDurabilityTests:158`, `:208`, `CheckpointSaveTests:17`, `CheckpointTests:63`). Heaviest by file: JournalListing 15,
  ContinueTests 11, JournalHolding 11, CheckpointTests 10, FailedJournalWrite 9, SetAside 7, PlainTextJournal 6. Many of these
  make two or three runs, each flushing every settle.
- `[NotInParallel(DiskHeavy.Key)]`: 1 use, `KilledProcessTests.cs:8`, the FlushedToDisk case of "every cut", which runs two
  continuations per cut of a ~20-line journal. The FlushedToDisk cases of `KilledProcessTests.cs:19` and `:39` are not marked
  (light). The other 88 flushing tests run in parallel.
- Real time: the only timeout is assembly-wide, 30 s (`tests/Directory.Build.props:24-30`). No `Thread.Sleep`, no `Task.Delay` of
  a finite real duration in scope: the four `Task.Delay` sites are infinite-until-cancelled (`CheckpointTests.cs:49`,
  `ContinueTests.cs:136`, `SnapshotAnswerTests.cs:339`) or on a fake clock (`WaitUntilAsyncTests.cs:55`). `Thread.Yield` in
  `PlainTextReporterTests.cs:1048,1054` (to widen an overlap) and `GC.Collect` with `Task.Yield` in a loop of up to 100
  (`ReporterTests.cs:294-298`). `ManualResetEventSlim` blocks a pool thread in `ReporterWaitTests.cs:461-495` until released.
- Large graphs: `SnapshotTests.cs:99` (312 tasks, >1,000 snapshots checked by replay), `SlotTryTests` (2 × 2,000 tasks on the core).

## 5. Flakiness risks, against the three known causes [inferred]

1. **Disk-bound timeouts on Windows.** The cause can still live in the 88 non-durability tests above that flush to the disk and run
   in parallel, since only one test takes the disk in turns. Largest per-test flush counts: two- and three-run tests in
   `GraphDiffersFromJournalTests` (3 runs in `:242`, `:306`, `:364`), `SetAsideTests:131` (3 runs), `JournalHoldingTests:222` (3 runs),
   `ContinueTests:261` (3 runs), `CheckpointTests:92` (3 runs).
2. **Reporter-signal race.** 14 unscripted live runs (`var x = Runner.RunAsync(...)` not awaited at once) [verified list]:
   | Site | Signal awaited | State then asserted | Fake clock advanced unpumped? |
   |---|---|---|---|
   | JournalDeletingTests:33 | `load.Started`, `holder.Source` | delete refused in use | no |
   | JournalHoldingTests:16, :40 | same | second run refused / options checked first | no |
   | JournalListingTests:118 | `load.Started` | listing: in use, 1 running | no |
   | JournalListingTests:140 | `load.Started` | copy of file: 1 running, 1 succeeded | no |
   | JournalListingTests:229 | `load.Started` | listing counts | no |
   | PlainTextJournalTests:39 | `b.Started`, `report.Started` | whole printed output | **yes**, `:43`, `:46` |
   | PlainTextReporterTests:313 | `prepare.Started` | lines 2 and 3 after filtering | **yes**, `:315` (up to 26 h) |
   | ReporterTests:16, :215, :252 | `PausedReporter.Paused`, `RecordingReporter.Ended` | lines and snapshots handed while paused | no |
   | ReporterTests:285 | `WeaklyWatchingReporter.Ended` | events let go (GC loop) | no |
   | SnapshotTests:38 | `reporter.Source`, `prepare.Started` | `source.Current` statuses and counts | no |
   | WaitingTests:320 | `reporter.Source`, `poll.Started` | other task ready, limit in use; full line list after | no |
   The signals awaited are body starts and reporter receipts; the assertions read state the loop applied before the signal
   (a body starts only after its start is applied and written), so most look sound. Where a race can live: `ReporterTests:285`
   depends on garbage collection within 100 tries; `WaitingTests:320-343` and `ContinueTests:182-192` assert the exact order of
   events from an unscripted run (deterministic only because one loop publishes them); `RecordingReporter.Ended` and
   `PausedReporter.Paused` are helpers whose only job is to wait until a reporter has handled an event, the kind the standards
   say no longer exists (CODING_STANDARDS "A test states its order and runs once").
3. **Clock race (#133, named in the task; not in issues.tsv, not looked up).** A `FakeTimeProvider` advanced on the test thread
   while an unscripted run is live and unpumped: `PlainTextReporterTests.cs:313-321` and `PlainTextJournalTests.cs:39-49` (table
   above). In `:313-321` how many "tasks:" lines print depends on when the reporter, on its own delivery, set its quiet-minute
   timer relative to the advance; the test filters every such line out (`:319`) rather than state the order. Also
   `JournalListingTests.cs:19` advances the clock from inside a task body on the thread pool during `Runner.RunAsync` (the
   asserted end time depends on the settle reading the clock after the body), and `WaitUntilAsyncTests.cs:375` advances inside a
   check during a scripted pump. `PlainTextReporterTests.cs:917-921` advances the reporter's clock from task bodies on purpose (the
   thread-safety test, which asserts only interleaving-free facts).

Other risks: `ConsoleStopTests` 8 of 10 tests start a scripted run with a paused body and never release or finish it
(`:146-156`), leaving runs live until the process ends [verified]; `ConsoleStopTests.cs:130` hooks the real console handlers of
the test process.

## 6. Behaviours in scope with no intent test protecting them

By capability (numbering from `01a-capabilities-v01.md`). Searched all of `tests/` with `grep -rlE` for the member names before
calling something a gap; where coverage is in another agent's files it is named.

- **I13 journal format is a fixed point**: no earlier-release journal holds `setAside` or `checkpointCleared` entries, a `Cancelled`
  settle, an `Unexpected` failure, omitted counts above zero, non-empty `limits`, non-zero journal-path counts, a `Complete` or
  `Stopped` end, two runs, a died run or a torn last line (section 3). No test reads a v1 file after the current writer appended
  to it. No test gives an unknown entry kind. [verified]
- **I11 every settle flushed before dependents start or its event is published**: whole-run tests that copy the file mid-run
  (`JournalTests:117`, `KilledProcessTests:39`, `SetAsideTests:203`, `CheckpointTests:63`) see data handed to the operating
  system whether or not it was flushed (`KilledProcessTests:39` passes under both durabilities by design), so they pin "written
  before", not "flushed before". Flushes are counted only as a lower bound of 8 over two runs (`JournalDurabilityTests:174`) and
  exactly per checkpoint save (`CheckpointSaveTests:17`, `:45`). Per-settle flushing is pinned only on the step core
  (`StepCoreEffectTests:37` "flushed"/"not flushed"). [verified]
- **I10 a second process is refused the journal**: only in-process runs are refused (`JournalHoldingTests:8`); no test uses a
  second process (`grep -rn Process.Start tests` finds only `Dagline.Testing.Tests/PackageTests.cs:52`). [verified]
- **J1 a checkpoint is private**: asserted for events and snapshots (`CheckpointTests:386`); not for the plain-text output
  or the listing. [verified by reading; inferred to follow]
- **F9 reading the real Ctrl+C / SIGTERM**: below the hook by design, checked by hand (stated at `ConsoleStopTests.cs:7-9`).
- **H6 plain text**: no gap in protection; the risk is the opposite (section 2).
- Members with no test in scope but tests elsewhere in the folder (other agent's files): `StopState.Deadline`, `Snapshot.WithWarnings`,
  `LimitUse.IsFull`, `BlockedTasks.Roots`, `TaskContext.StatusOf`, `DrainRequested`, `RunOutcome.ToExitCode` (grep found each in
  1-3 files outside scope).

## How I searched (for judging completeness)

- Test and case counts: `grep -c '\[Test\]'`, `grep -c '\[Arguments('` per file.
- Helper usage: `cat <29 files> | grep -cE <pattern>` for lines and `grep -lE` for files (patterns in the helper table);
  counts are matching lines, not occurrences.
- Default-durability tests: awk per `[Test]` body; numbers are per test, not per call site (167 call sites by line grep).
- Live unscripted runs: `grep -nE '= Runner\.RunAsync\('`.
- Real time: `grep -nE 'Task\.Delay|Thread\.Sleep|SpinWait|\.WaitAsync\(|Thread\.Yield|GC\.Collect|ManualResetEvent'`.
- Plain-text blast radius: `grep -rF` of `run started: `, ` run ended: `, `"tasks: ` across `tests/`.
- Avoid terms: grep of test method names for the glossary's _Avoid_ words.
- Everything else by reading the files in full.
