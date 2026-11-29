# 01b: Capabilities added after v0.1 (#81–#160) and today's external surface

Question (step 1b): what capabilities did the issues after v0.1 add or change, and what is the whole external surface today,
with any behaviour on it that no issue asked for?

## How this was gathered

- Issues: every number ≥ 81 in an issue list exported for the review (not kept) (55 issues: #81, #82, #85–#87, #92, #93, #95–#98, #100–#103,
  #105–#114, #116–#119, #139–#158, #160), plus open #69 and #79. Fetched with
  `gh issue view <n> --repo cquillen/dagline --json number,title,body,comments` into the session scratchpad.
  Read in full: #81, #82, #92, #93, #103, #139 (all sections). Read Problem/Solution/Implementation Decisions: #85, #95, #100, #116.
  Children (#86, #87, #96–#98, #101, #102, #105–#114, #117–#119, #140–#158): "What to build" plus acceptance criteria
  headings, and the comment sections (mostly "Done in #NN" or benchmark tables). #160, #69, #79 read in full.
- What landed: `CHANGELOG.md` `[Unreleased]` (lines 8–58) and `[0.1.0]` (lines 60–150), `docs/adr/0014`, `0015`, `0016` in full,
  `git log 4b8575c..HEAD` (the commits after the 0.1.0 release) and the bodies of the PRs with no issue (#127–#133).
- Surface: `src/*/PublicAPI.Shipped.txt` + `PublicAPI.Unshipped.txt`, combined by a script (shipped plus unshipped, minus every
  `*REMOVED*` line). The script counts a line as a type when it has no member part, and as a member otherwise. Enum values,
  constructors and `init` accessors each count as one member. "Record boilerplate" = `Equals`, `GetHashCode`, `ToString`,
  `<Clone>$`, `operator ==`/`!=`, `EqualityContract`, `PrintMembers` and copy constructors, counted apart.
- Usages: `grep -rE <name> src/<pkg> samples tests docs/articles -l` per candidate member (counts of files given below).
- Not covered: I did not read source files beyond the few cited lines; I did not check whether each Unshipped member is
  documented in `docs/articles` beyond the grep counts; #86/#87/#101/#102 acceptance criteria were skimmed, not checked item by
  item, since #139 replaced that structure.

## Part 1: capabilities and behaviour changes, by issue

Legend: **In force** = still true at e400198, checked against CHANGELOG / ADR / PublicAPI as cited. Issue text is [verified];
"in force" is [verified] where a CHANGELOG line or PublicAPI line is cited, else [inferred].

### Ending a run early: drain, stop, the run handle (#92, ADR 0014, then #139/#147/#152, ADR 0016)

| Intent (glossary terms) | Issue | In force? |
|---|---|---|
| Ending a run early is two things: a **drain** (start nothing new, *after* tasks included; running tasks finish; their token is not signalled; no time limit; invisible to tasks) and a **stop** (start nothing new, signal tasks' token, wait the **grace period**, then **let go**). | #92 brief | Yes. CHANGELOG:28–29. |
| A stop is the run's `CancellationToken`, as .NET callers expect; cancelling never makes the run throw. | #92, #139 stories 4, 22 | Yes. CHANGELOG:29; `Runner.RunAsync/Start(..., CancellationToken)` Unshipped. |
| Only the grace period running out ends the wait after a stop: no second request, no reason enum. `GraceEndReason`, `GraceEnded.Reason` removed. | #92 | Yes. CHANGELOG:17; `*REMOVED*Dagline.GraceEndReason` Unshipped. |
| `DrainRequested` event, published once, before any `StopRequested`; `Snapshot.Drain` (`DrainState.RequestedAt`). | #92 | Yes. Unshipped lines for `DrainRequested`, `DrainState`, `Snapshot.Drain`. |
| `DrainSignal` (#92's replacement for `StopSignal`) | #92 | **No**: removed by #139/#152 before release; `StopSignal` is `*REMOVED*` and no `DrainSignal` exists in any PublicAPI file. |
| Starting a run returns the **run**, a handle: `Drain()`, `Stop()`, `Current`, `Result`. One-call `RunAsync` stays as the same run awaited. Token and `Stop()` are one request; late requests change nothing; holds no resource. | #139 stories 1–10, 30; #152; ADR 0016 | Yes. `Dagline.Run` Unshipped; CHANGELOG:27. |
| A token already cancelled at start: tasks become ready, none starts, run ends stopped. | #139 story 7; ADR 0015 | Yes. `Run.Start` XML doc, `src/Dagline/Run.cs:103–106`. |
| A drain cannot be asked for before the run exists. | ADR 0016 consequence (deliberate) | Yes. CHANGELOG:15. |
| `ConsoleStop.Hook(Run)`: 1st Ctrl+C drains, 2nd Ctrl+C or any SIGTERM stops, later presses not swallowed (OS ends process). Hooks nothing before a run exists. | #92 (as token/drain), reshaped by #139 stories 23–25, #152 | Yes, in #139's shape. CHANGELOG:18, 30. |
| `ConsoleStop` in the core package, `Dagline` namespace; SIGTERM handled (F05, F20). | #103, #108 | Yes (in core), but #108's "each SIGTERM counts as one request, a second ends the grace period" is **superseded** by #92/#139 (no second request). |
| The grace period starts before `StopRequested` is published. | PR #133 (no issue); then #139 invariant "the grace timer exists before a reporter can hear of the stop" | Yes. CHANGELOG:54. |

### Run outcome, failed journal writes (#116–#119, then #139/#151/#153)

| Intent | Issue | In force? |
|---|---|---|
| A failed journal write is tested as a whole run through one internal hook on one journal's stream (`InternalsVisibleTo` for test support). | #116–#119 | Yes, extended: the hook is now `Journal.WithWatchedFile` and also sees flushes (CODING_STANDARDS.md "Two internal test hooks"). [verified] |
| Fourth **run outcome** `Unrecorded`: precedence over complete/incomplete/stopped; exit code 3; nothing thrown from the run; `RunResult.JournalError`, `RunEnded.JournalError`; `RunEnded.Outcome` non-null; `RunEnded.Error` removed. | #139 stories 12–18, #151, #153 | Yes. Unshipped `RunOutcome.Unrecorded = 3`, `RunResult.JournalError`, `*REMOVED*Dagline.RunEnded.Error`. |
| Failed end entry alone: keep the outcome reached, carry the error, journal lists the run as died. | #100 (kept), #139 story 16 | Yes. CHANGELOG:37. |
| After any failed write nothing more starts: a task whose start entry failed does not start; dependents of an unwritten settle become ready but do not start; Dagline stops the run (`StopRequester.Dagline`) unless already stopped; neither drain nor app token shortens that grace period. | #139 stories 34–36, Impl. "A failed write"; #151 | Yes. CHANGELOG:16–17. |
| `JournalWriteException` thrown only to a task whose checkpoint save failed, or saved after an earlier failure. | #139, #153 | Yes. `src/Dagline/JournalWriteException.cs:3–8`. |

### End of run: reporter wait (#139, #148, #154)

| Intent | Issue | In force? |
|---|---|---|
| **Reporter wait** (`RunOptions.ReporterWait`, 30 s default, unlimited allowed), measured on the run's clock from when `RunEnded` is queued, in every run; a busy reporter is dropped (token cancelled, queued events let go, `ReporterErrors` gets `OperationCanceledException`). The run's token no longer drops reporters. | #139 stories 19–21, 32, 69–71; #148, #154 | Yes. Unshipped `RunOptions.ReporterWait`; CHANGELOG:21, 35. |
| (#92's rule "a token cancelled after every task ended drops busy reporters") | #92 | **No**: replaced by the reporter wait. |
| On `InstantClock`, a limited reporter wait runs out at once. | Consequence, no issue asked | Yes. CHANGELOG:23 (listed as breaking). [verified] |

### Journals (#141, #110, #139/#149/#150)

| Intent | Issue | In force? |
|---|---|---|
| **Journal durability** per run: `JournalDurability.FlushedToDisk` (default) or `HandedToOperatingSystem`; checkpoints follow it; a continuing run chooses afresh; file identical. | #139 stories 26–28, #141 | Yes. Unshipped `JournalDurability`, new `Journal.New/Continue` overloads. |
| Harness's own temp journal uses `HandedToOperatingSystem`. | #141 | Yes. CHANGELOG:45. |
| `Journals.ListAsync` returns `JournalListing` (`Journals`, `Unreadable` with path + exception); one bad file never throws the listing. `Journals.IsValidId`. Exceptions carry `Id`/`Directory`. `JournalOpenException` → `JournalAccessException`. `JournalSummary.IsFinished`, `Counts` is `TaskCounts`. | #103 F08/F09/F13–F15, #106, #110 | Yes (Shipped). |
| A journal written by the alpha is continued by later versions; an older Dagline refuses a newer format; a v1 anchor test. | #103 F18, #113 | Yes (stated policy) [inferred: anchor test not opened]. |
| A settle is on disk before any dependent starts; a body starts only once its start entry is written (two writes per settle-and-start step, the second not flushed); journal closed before `RunEnded` is published. | #139 Impl., #149 | Yes. ADR 0015 rule 2. |
| Checkpoint save completes when on disk, blocks no thread, reads its token only at the call, reads back once completed; refused after settle/let-go. | #139 stories 50–56, #150 | Yes. ADR 0015 consequences. |
| A journal's description is kept on one line (also for a 0.1.0 journal). | **PR #131, no issue** | Yes. CHANGELOG:49. |
| Listing leaves out a journal whose directory is deleted mid-listing; an end entry with an unknown outcome is `Unreadable`. | **PR #128 and #139 work, no issue** | Yes. CHANGELOG:57–58. |

### Task reports (#95/#96/#98, #139/#146)

| Intent | Issue | In force? |
|---|---|---|
| Message, status text, waiting text each one line; empty means none (so an empty message clears it). | #95, #96, #98 | Yes [inferred from #95 text; CHANGELOG 0.1.0 line 108 says `NodeSnapshot.StatusText` holds text "as the task gave it", so whether status text is flattened is unclear — not checked in source]. |
| Progress is a **sample** (overwritten in the task's own place, read when a snapshot is built); kept warnings/detail/message/reported failure/waits are inputs applied in call order; beyond the 100 kept only counted on the task side. | #139 stories 41–49, #146; ADR 0015 rule 3 | Yes. |
| A report shows in `Current` once applied; its time is when the run applied it. Waits/messages in a tight loop are documented misuse. | #139 stories 60–62 | Yes. CHANGELOG:16; ADR 0015 consequences. |
| A step's events share one progress sample (taken as the first is published). | ADR 0015 amendment 2026-11-28 (during #139 work, no issue) | Yes. CHANGELOG:16. |
| `WaitUntilAsync` resumes on the body's context (no `ConfigureAwait(false)`). | #139, #155 | Yes. CHANGELOG:46. |

### Snapshot answers (#95, #96, #98, #103/#111, PR #131)

| Intent | Issue | In force? |
|---|---|---|
| `TaskCounts` (indexer, `Total`, `Settled`, `Unsucceeded`, `EarlierSuccesses`, `Waiting`, `Working`) everywhere counts appear; no public ctor. | #95, #98 | Yes (Shipped). |
| `NodeSnapshot.WarningCount`, `IsWaiting`, `IsWorking`, `Ran`; `Snapshot.Waiting`, `Working`, `TryGetBlocked`; `StopState.By`; `NodeStatusExtensions.IsSettled`. | #95, #96 | Yes (Shipped). |
| Rule: a snapshot member is public only if it answers by a core-owned rule and a reporter here asks it. | #95 | Yes, with an endorsed exception "A snapshot member a spec asks for" (CODING_STANDARDS.md, Endorsed patterns). |
| `Snapshot.EarlierSuccesses`. | #103 F16, #111 | Yes. |
| `LimitUse.IsFull`, `Snapshot.WithWarningsInThisRun`, `Snapshot.EarlierSuccessesWithWarnings`. | **PR #131 (`e79eea8`), no issue** | Yes (Unshipped). Commit body lines 37–40 [verified]: added because both reporters' summaries split `WithWarnings` themselves, and the header counts full limits. Fits #95's rule; no issue asked. |

### API corrections before the alpha (#103, children #105–#114)

All landed in PR #115 (each child's comment "Done in #115 (b124fe6)") [verified]. Still in force unless noted:
F01/F02 `TaskContext` verbs (`SetStatusText`, `SetCount`, `SetMessage`, `AddDetail`, `AddWarning`, `WaitUntilAsync`, `BeginWaiting`);
F21 `MaxRunningTasks` / `Snapshot.RunningTasks`; F07 `GraceEnded` (its `GraceEndReason` since removed by #92); F03 internal ctors and
get-only properties on events and small data types ("may stay records"); F04 sealed classes `Journal`, `RunResult`, `JournalSummary`,
`NodeSnapshot`; F06 `SpectreReporter.Create(options)` with `SpectreOptions.PlainText`; F17 `TaskOutcome.StatusText/WaitingText/Checkpoint`
and `TaskHarness.For(..., checkpoint)`; F14 `RunConfigurationException.Problems`; F18 compatibility policy (exit codes 0/1/2 stable — now
0/1/2/3 per #139 story 17); F19 `IsAotCompatible`; F11 PublicApiAnalyzers. #103's "decisions that stand" included "`StopSignal` in place
of a `CancellationToken`" — **overturned** by #92/#139.

### Testing package (#93, #139/#155)

| Intent | Issue | In force? |
|---|---|---|
| `TaskHarness.RunAsync` / `RunUntilWaitingThenStopAsync` take a `CancellationToken`, passed through. | #92 | Yes (Unshipped Testing). |
| With no clock passed, stopping at a wait does not hang on a body that delays first. #93 did it with a clock that read the live snapshot. | #93 | Intent yes; **mechanism superseded**: #139/#155 deleted that clock; harness now pumps a `ScriptedRun` and fires its own clock's next timer when idle. CHANGELOG:20. |
| **Scripted run** (`ScriptedRun`: `Start`, `Run`, `Pump`, `PumpLoop`, `PumpBodies`, `PumpReporters`, `PumpUntil(Async)`, `Advance`, `FireNextTimer`, `Finish`), with stated limits (exact only when everything a body awaits is completed by the test/clock/run; `InstantClock` cannot make it exact; never block on a continuation queued to the host). | #139 stories 72–79, #155 | Yes (Unshipped Testing). Adds `ScriptedRun.TimeProvider`, not in #139's shape [verified: absent from #139's code block]. |
| Harness behaviours no issue asked for, listed as breaking in CHANGELOG:20: a body starts on the calling thread under the harness's context, so `.Result`/`.Wait()` on its own async work hangs; a wait that begins and ends before the run is next idle is never seen, so `RunUntilWaitingThenStopAsync` does not stop there; two delays in flight move the clock to the later, not the sum. | consequence of #155 | Yes [verified CHANGELOG text]. |
| **Host seam** `IRunHost` + `Run.Start(Graph, RunOptions, IRunHost, CancellationToken)` public for `Dagline.Testing` only. | #139 Impl. "Public surface", #155; ADR 0015 rule 4; AGENTS.md | Yes. |

### Performance (#81, #82, #97, #142)

- #81: stop the walk over ready tasks once the max running tasks is full; no copy of the ready set. Landed (CHANGELOG 0.1.0 does not list it
  as a feature; it is behaviour-preserving) [inferred landed: #82 says "includes the fix of #81"].
- #82: when a limit is given back, held tasks are released one at a time in declaration order; slot tries grow linearly; guard test
  counting slot tries via `InternalsVisibleTo` for `Dagline.Tests` ("a new precedent"). Landed in PR #137 (`f23c356`); CHANGELOG:55. The
  `InternalsVisibleTo Dagline.Tests` is in `src/Dagline/Dagline.csproj:17` [verified].
- #97: a benchmark project (BenchmarkDotNet, `benchmarks/Dagline.Benchmarks`), not in `dotnet test`. #142: the 20,000-tasks-ready-in-one-step
  scenario. #139 cutover gate: no scenario slower or allocating more, beyond noise. In force (AGENTS.md "Measure a run").

### Pure refactors (no user-visible intent) and the structure they asked for

| Issue | Structure asked for | Still in force at e400198? |
|---|---|---|
| #85, #86 | `TaskInstance`: one internal type owns one task's status, data, reported-failure flag and open waiting scopes; forward-only status table (ADR 0003) in one place; one settle path (let go = settle with the left-behind outcome). | `TaskInstance` exists (`src/Dagline/TaskInstance.cs`) [verified by grep]; whether it still owns all of that not checked. |
| #85, #87 | `RunSteps`: single-threaded step core, no lock/clock/thread; returns `Step`s; the run is a shell owning lock and effects; the cap rule only inside `Slots`. | **Replaced** by #139: `RunSteps` no longer exists; the core is `src/Dagline/Loop/StepCore.cs`, returning a closed set of effects to `RunLoop`. The no-thread/no-clock/no-await rule for the core carries over (#139 "The step core"). `Slots` and `HeldTasks` exist. |
| #100, #101 | `JournalRecorder` on the shell side builds entries from events, owns flush policy and failure latch. | **Reversed** by #139: "The journal's entries are decided by the core and are no longer worked out from events". No `class JournalRecorder` in `src/` [verified by grep]. |
| #100, #102 | `RollUp`: owns run and group counts, earlier successes, waiting, warnings, which groups changed/settled, a group's status; glossary term **Roll-up**. | Yes: `src/Dagline/RollUp.cs` exists; #139/#145 say "the roll-up's counts ... carry over". |
| #116–#119 | One internal journal stream hook; tests take failed-write events from real runs; reflection-built events deleted. | Yes, generalised (watches flushes too). |
| #140 | A task's context reaches its run through an internal seam (so two engines could coexist). | Probably still present as the context→loop link [inferred; not checked]. |
| #143, #144 | New engine beside the old, temporary engine switch in test support, second CI run. | **Deleted at cutover** (#152) by design. |
| #139 Impl. | One internal record of each change, from which journal entries, events, the roll-up and the snapshot are derived; run life (not started/running/draining/stopping/ended) one internal value, not public; readiness, blocking and set-aside one propagation over unmet-dependency counts (`Loop/UnmetDependencies.cs` exists). | In force per ADR 0015 [file existence verified; content not checked]. |
| #157, #158 | Repeated-run (50×) tests replaced by single scripted runs that state their order; helpers that synchronised on reporters or timers deleted; standard "a test states its order and runs once". | Yes: CODING_STANDARDS.md "Tests" [verified]. |
| #139 Testing | Step-core effect-list tests (`StepCoreEffectTests`) as an endorsed exception to "a test is a whole run", via `InternalsVisibleTo Dagline.Tests`. | Yes: CODING_STANDARDS.md "The effect lists" [verified]. |
| PRs #127, #129, #130, #132 (no issue) | `/simplify` passes: one overflow rule for panes, `Slots.Take` without a capturing lambda, `TaskInstance.Settle` without a bool, etc. | Not traced individually. |

Structural rules that are therefore deliberate (from issues/ADRs, not accidents): one loop owns a run and only it touches run state;
inbox is the only way in; core returns ordered effects and decides everything, a record is always the last effect; host is a seam with a
test implementation; reporters get an `ISnapshotSource`, never the `Run` (verified: `RunStarted` is built with `CurrentSnapshot`,
`src/Dagline/Loop/RunLoop.cs:74–75`, `StepCore.cs:338`, not the `Run`, so a reporter cannot downcast to `Run`); roll-up is its own
module; slots and held tasks own the limit rule; internals open only to `Dagline.TestSupport` and `Dagline.Tests`
(`Dagline.csproj:16–17`); `Dagline.Testing` uses public API only.

### Open issues

- **#160** (open, needs-triage): turn on IDE0390/IDE0391 (async method with no await; CS1998 was removed in .NET 10) and VSTHRD110 or
  MA0134 (dropped `Task` in synchronous code). About 55 such test methods found by script during PR #159. Tooling only, no product intent.
- **#69** (open, ready-for-human): manual terminal check of the Basic sample. Its criteria are **stale against today's behaviour**
  [verified]: "One Ctrl+C shows the stop banner with a countdown ... exit code 2" and "Two Ctrl+C presses end the wait at once"
  (lines 18–19), whereas today the first Ctrl+C drains (DRAINING banner) and the second stops, and nothing ends the grace period early
  (CHANGELOG:17, 30, 32, 47).
- **#79** (open, ready-for-human): manual walk-through of the Batch sample; "One Ctrl+C shows the stop banner and the waiting tasks end
  cancelled" (line 16) is also stale for the same reason [verified]: one Ctrl+C now drains, and a waiting task under a drain is not
  signalled.

## Part 2: the external surface today

Totals (script over the six PublicAPI files): **70 public types, 288 declared members, plus 171 record-boilerplate members**.
- `Dagline`: 62 types, 242 members (+158 boilerplate). (The script's 63rd "type" was the `~override Dagline.NodePath.Equals` line,
  `PublicAPI.Shipped.txt:430`, and is excluded.)
- `Dagline.Spectre`: 3 types, 15 members (+7). Unshipped is empty.
- `Dagline.Testing`: 5 types, 31 members (+7).

### By capability area

| Area | Types | Members | +boilerplate | Types |
|---|---|---|---|---|
| Graph building | 11 | 36 | 19 | `GraphBuilder`, `GroupNode`, `TaskNode`, `Node`, `Graph`, `NodePath`, `TaskBody`, `Dependency`, `DependencyKind`, `GraphException`, `GraphProblem` |
| Running, the run handle, options | 5 | 26 | 7 | `Runner` (`Start`, `RunAsync`), `Run` (`Drain`, `Stop`, `Current`, `Result`, static `Start` with host), `RunOptions` (15: `Journal`, `TimeProvider`, `Reporters`, `Limits`, `MaxRunningTasks`, `GracePeriod`, `ReporterWait` get/init + ctor), `RunConfigurationException`, `DaglineException` |
| Task context and reporting | 2 | 16 | 0 | `TaskContext` (15), `ReportedFailureException` |
| Outcomes, results, statuses | 7 | 22 | 7 | `RunResult`, `RunOutcome` (4 values), `RunOutcomeExtensions.ToExitCode`, `ReporterError`, `FailureKind`, `NodeStatus` (7), `NodeStatusExtensions.IsSettled` |
| Snapshot | 10 | 77 | 35 | `Snapshot` (27), `NodeSnapshot` (26), `TaskCounts` (7), `LimitUse`, `StopState`, `DrainState`, `StopRequester`, `BlockedTasks`, `JournalInfo`, `ISnapshotSource` |
| Events and the reporter seam | 11 | 19 | 82 | `IReporter`, `RunEvent`, `RunStarted`, `TaskStatusChanged`, `WarningAdded`, `WaitingChanged`, `GroupSettled`, `DrainRequested`, `StopRequested`, `GraceEnded`, `RunEnded` |
| Journals | 13 | 37 | 7 | `Journal`, `JournalDurability`, `Journals`, `JournalListing`, `JournalSummary`, `JournalRunSummary`, `JournalEnding`, `UnreadableJournal`, 5 exceptions (`Access`, `Format`, `InUse`, `NotFound`, `Write`) |
| Plain-text reporter | 1 | 2 | 0 | `PlainTextReporter` |
| Console stop | 1 | 2 | 0 | `ConsoleStop` (`Hook(Run)`, `Dispose`) |
| Host seam | 1 | 5 | 0 | `IRunHost` (`RunLoop`, `StartBody`, `DeliverToReporter`, `Signal`, `CompletionOptions`); plus `Run.Start(…, IRunHost, …)` counted under Running |
| Spectre display | 3 | 15 | 7 | `SpectreReporter.Create`, `SpectreOptions` (`PlainText`, `Display`, `Ascii`, `Console`, `TimeProvider`), `DisplayMode` |
| Testing | 5 | 31 | 7 | `TaskHarness` (4), `TaskOutcome` (9), `ScriptedRun` (12), `InstantClock` (6), `ClockGuardException` |

Observations on the shape [verified from the counts]: the snapshot area is the largest by far (77 of 288 members, 27%), and two types,
`Snapshot` and `NodeSnapshot`, hold 53 members. The 11 event types declare only 19 members of their own but carry 82 boilerplate
members, because they are records (value equality, `<Clone>$`) though only Dagline constructs them (#103 F03 allowed "may stay
records").

### Surface no capability seems to need, or that serves one internal/test purpose

1. **`IRunHost` (5 members) and `Run.Start(Graph, RunOptions, IRunHost, CancellationToken)`** [verified]: XML doc says it is "public for
   `Dagline.Testing` ... An app never implements it" (`src/Dagline/Loop/IRunHost.cs:3–7`). Only caller of `Run.Start` outside the core:
   `src/Dagline.Testing/ScriptedRun.cs:111`; core caller `src/Dagline/Runner.cs:144`. Two implementations: `ThreadPoolHost` (internal)
   and `ManualHost` (`src/Dagline.Testing/ManualHost.cs`). This is an ADR-named seam (ADR 0015 rule 4, AGENTS.md), so deliberate, but
   nothing prevents an app from implementing it. `CompletionOptions` is a property, where ADR 0015 lists the fifth host duty as "resume
   whoever awaits"; the property is how that duty is expressed (`IRunHost.cs:50–56`). Note also two start entry points with different
   homes: `Runner.Start` and static `Run.Start`.
2. **`DaglineException`'s three public constructors, class unsealed** [verified `src/Dagline/DaglineException.cs:10–27`]: lets
   consumers derive and throw their own `DaglineException`s; grep finds no `DaglineException(` call in samples, tests or docs (0 files).
   Every derived exception in the core has an internal constructor. No issue asks consumers to derive [inferred].
3. **`JournalWriteException.Snapshot`** [verified `JournalWriteException.cs:26–37`]: introduced in v0.1 when the run threw this exception
   to the app; since #139 it is thrown only to a task's checkpoint save, which now receives a whole run snapshot. No #139 story asks for
   it; grep: used in 5 core files, 1 test file, 0 samples [inferred: a leftover of the old contract].
4. **`ScriptedRun.TimeProvider`** [verified]: not in #139's shape; doc says it is the run's clock (scripted run's own or the one passed).
   Used in tests (28 test files mention `ScriptedRun`; not counted per member) [inferred: convenience for tests].
5. **`LimitUse.IsFull`, `Snapshot.WithWarningsInThisRun`, `Snapshot.EarlierSuccessesWithWarnings`** [verified]: added by PR #131 with no
   issue. Each is used by `Dagline.Spectre` (1 file each) and the core's plain-text reporter (`IsFull`: 1 core file; the two lists: 2 core
   files). They meet #95's rule (core rule, a reporter here asks) but no issue asked for them.
6. **`InstantClock`** [verified]: no longer the harness's default clock (CHANGELOG:20) and documented as unable to make a scripted run
   exact; still used by the Batch sample's tests (3 sites, `samples/Dagline.Samples.Batch.Tests`) and 6 test files, so it still serves
   consumers. Its interaction with `ReporterWait` (runs out at once) is a breaking note no issue asked for (CHANGELOG:23).
7. **Record boilerplate on Dagline-created types** (171 members across the three packages): `Equals`/`==`/`<Clone>$` on events,
   `StopState`, `DrainState`, `LimitUse`, `JournalInfo`, `TaskOutcome` and others. No capability uses event value equality [inferred];
   #103 explicitly permitted it.
8. `NodeStatusExtensions.IsSettled`, `Snapshot.TryGetBlocked`, `Snapshot.Waiting/Working` each have a public-rule justification (#95/#96)
   and are used by both reporters (grep: `TryGetBlocked` 2 core + 2 Spectre files) [verified counts]. Not flagged.

### Reference consumers: the samples' `Program.cs`

- `samples/Dagline.Samples.Basic/Program.cs` (53 lines) [verified]: `GraphBuilder`, `Group`, `Task`, `Requires`, `Build`;
  `TaskContext.SetStatusText`, `SetCount`, `SetMessage`, `TimeProvider`, `CancellationToken`; `Journals.ListAsync`, `JournalListing.Journals`,
  `JournalSummary.IsFinished/Ending/Id`, `JournalEnding.InUse`, `Journal.New/Continue`; `Runner.Start`, `RunOptions {Journal, Reporters}`,
  `SpectreReporter.Create()`, `ConsoleStop.Hook(run)`, `run.Result`, `RunOutcome.ToExitCode()`. Its final comment (line 52) lists exit codes
  0, 1, 2 only and omits 3 for `Unrecorded` [verified: stale beside CHANGELOG:22].
- `samples/Dagline.Samples.Batch/Program.cs` (201 lines) [verified]: as Basic plus `GroupNode.Limit`, nested groups, `After`, `TaskNode`
  list, `GraphException`, `RunOptions.MaxRunningTasks/Limits`, `SpectreOptions {Display, Ascii}`, `DisplayMode.Never/Auto`,
  `JournalListing.Unreadable` (`FilePath`, `Exception`), `JournalSummary.Description/Runs`, and catches `RunConfigurationException`,
  `JournalInUseException`, `JournalNotFoundException`, `JournalAccessException`, `JournalFormatException` from `Runner.Start`. Its task bodies
  (`BatchTasks.cs`) use 12 of the 15 `TaskContext` members (grep of `context\.[A-Z]\w+`): `AddWarning`, `CancellationToken`, `Checkpoint`,
  `ClearCheckpointAsync`, `Fail`, `SaveCheckpointAsync`, `SetCount`, `SetMessage`, `SetStatusText`, `StatusOf`, `TimeProvider`, `WaitUntilAsync`.
  Its tests use `TaskHarness.For`, `RunAsync`, `RunUntilWaitingThenStopAsync`, `InstantClock`, `TaskOutcome.Status/Waited/WaitingText/Warnings/Checkpoint`.
- Neither sample uses: `Runner.RunAsync`, `Run.Drain/Stop/Current`, any event type or `IReporter`, `PlainTextReporter` directly,
  `Snapshot`/`NodeSnapshot` members, `JournalDurability`, `RunOptions.GracePeriod/ReporterWait/TimeProvider`, `Journals.DeleteAsync/IsValidId`,
  `TaskContext.AddDetail/BeginWaiting`, `ScriptedRun` [verified by reading both files; `BeginWaiting`/`AddDetail` absent from the
  `BatchTasks.cs` grep].
