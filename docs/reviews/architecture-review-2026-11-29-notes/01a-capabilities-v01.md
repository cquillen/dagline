# 01a: Capabilities Dagline v0.1 was specified to have

Question: what capabilities was v0.1 specified to have, grouped by area, and which issue specified each? Recorded as intent, in today's
glossary terms, with what later specs (#103, #139) and ADRs changed or dropped.

## How this was gathered

- Read in full: #3 (map, body and closing comment), #32 (body and reconciliation comment), the six slice specs #37, #46, #53, #60, #70, #74
  (bodies and comments), #103 (body), #139 (Problem, Solution, Public surface, Dagline.Testing, How it is built, Out of scope, Further notes).
  Fetched with `gh issue view <n> --repo cquillen/dagline --json title,body,comments` into the session scratchpad.
- Child tickets #38–#45, #47–#52, #54–#59, #61–#69, #71–#73, #75–#79: #69, #77 and #79 read in full; for every other child, the acceptance
  criteria (`grep -E '^- \[ \]'`) and the comment sections (all comments are "Done in #NN" lines, on #50–#52, #75–#78). Child criteria restate
  their parent spec; the few that add something are listed under "Design constraints stated only in children" below.
- Wayfinder issues #4–#31: only through the one-line decisions the map (#3) records for each. Not opened individually. Where the Spec column
  cites #4–#31 it means "as summarised in #3".
- Public API: `src/Dagline/PublicAPI.{Shipped,Unshipped}.txt`, `src/Dagline.Spectre/...`, `src/Dagline.Testing/...`, concatenated and grepped.
  Shipped = the alpha baseline (after #103; it still holds `StopSignal` and `RunAsync(…, StopSignal?)`). Unshipped = everything since that
  baseline: the ADR 0014 drain/stop split *and* the #139 cutover together. Where a member is credited to #139 from Unshipped alone, it is
  [inferred] unless #139's text names it.
- **Member-by-member diff:** every type/member named in the six slices' *Public surface* blocks (182 names, grepped in one shell loop) was
  checked against the six PublicAPI files. 166 are present in Shipped. The 16 absent are all accounted for: 14 renamed by #103
  (`TaskContext.Status/Count/Warn/Message/Detail/Waiting/WaitUntil`, `RunOptions.Cap`, `Snapshot.Cap`, `StoppedWaiting.Reason`,
  `StoppedWaitingReason`, `JournalSummary.Finished`, `JournalOpenException`, `SpectreReporter.Auto`); 2 folded into
  `TaskCounts.EarlierSuccesses` (`GroupSettled.EarlierSuccesses`, `NodeSnapshot.EarlierSuccesses`; `GroupSettled.Counts` and
  `NodeSnapshot.Counts` are now `TaskCounts` [verified]; credited to #98 "TaskCounts and the group roll-up" by title [inferred]). Of the 166
  present, these are `*REMOVED*` or re-signatured in Unshipped: `StopSignal` (all members), `Runner.RunAsync`, `ConsoleStop.Hook`,
  `Journal.New/Continue`, `RunEnded.Outcome/Error`, `GraceEnded.Reason` (ADR 0014/0016 and #139).
- **Docs clause check:** a key term for each clause of each slice's *Docs and housekeeping* bullets grepped against the article it names, 11
  articles, 127 term/article pairs (`grep -ciE`). Every pair had ≥1 hit except `journals.md | "one directory"`, which is present in other
  words (`journals.md:57` "Give each kind of graph a directory of its own"). A hit means the term is there, not that the clause is fully met.
- Docs: `grep -n '^#'` over `docs/articles/*.md` for section inventory, then targeted greps (commands in each "trace" below). `docs/adr/*.md`
  first paragraph of each of the 16 ADRs.
- I did not read any source file, and did not read issues outside 3–79 except #103 and #139. Titles of #81–#160 from an exported issue list (not kept) are cited
  only where a title alone makes the link plain, marked [inferred].

## Build order of areas

From #3 "Build slices" and each slice's "blocked by" line [verified]:

1. Slice 1, #37 (children #38–#45): graph building and validation, run with no journal, statuses, both dependency kinds, blocking, limits and
   max running tasks, what a task reports, events, snapshot, reporter delivery, plain-text reporter. Docs: Concepts, Defining a graph,
   Writing tasks, Running (half), Reporters, glossary page, API reference. `tests/Dagline.TestSupport` created.
2. Slice 2, #46 (#47–#52): stop, grace period, cancelled, stopped outcome, waiting marker, wait helper, stop/wait plain-text lines.
3. Engine refactor #85–#87 (step core + shell, task instance) inserted before slice 3: #53 says it is "blocked by #85" and was revised in triage
   for it [verified, #53 body]. Not a capability, but it is when the first engine structure was set.
4. Slice 3, #53 (#54–#59): journals (new/continue/none), earlier successes, set-asides, checkpoints, listing/deleting/locking, crash promise,
   failed write, journal plain-text lines. Docs: Journals, Running part of the work.
5. Slice 4, #60 (#61–#69) and slice 5, #70 (#71–#73), in parallel after slice 3: terminal display + Ctrl+C hook + Basic sample + Getting started;
   `Dagline.Testing` (harness, instant clock) + Testing your tasks.
6. Slice 6, #74 (#75–#79): the Batch acceptance sample, its harness tests, three CI runs, README.

Then, outside scope but changing v0.1 intent: #81/#82 (quadratic start, titles), #92/#93 and ADR 0014 (drain/stop split), #95–#98 (snapshot
answers, TaskCounts), #100–#102 (journal recording and roll-up owners), #103 (API corrections before alpha), #105–#114 (its children), #139
(one loop owns a run; children #140–#158).

## Capabilities by area

Legend: **Spec** = specifying issue(s); **API** = public entry point today (Shipped, or Unshipped where it changed since the alpha);
**Changed** = later change. Intent and Spec cells for #37–#79, #103 and #139 are [verified] against the issue text; API cells are [verified]
against the PublicAPI files. Wayfinder numbers (#4–#31) are "via #3". "Added later" cells with no issue named, and any credit given from an
issue *title* only, are [inferred].

### A. Graph model, building and validation

| # | Intent | Spec | API | Changed |
|---|---|---|---|---|
| A1 | Build a graph with plain statements and loops; adding a group returns a handle that is also the scope for its children | #37 US1–2; #14 (map) | `GraphBuilder.Group/Task`, `GroupNode.Group/Task` | – |
| A2 | Consumer chooses every segment; a path is the node's identity across runs; tasks at the root and groups at any depth; empty groups legal | #37 US3,5,6; #6; ADR 0001 | `NodePath.Parse/TryParse/Segments/Parent` | – |
| A3 | Optional title separate from segment | #37 US4 | `TaskNode.Title`, `GroupNode.Title` | – |
| A4 | Validate the whole graph at build, every problem in one exception (invalid segment, duplicate path, case-only sibling clash, foreign handle, self/ancestor dependency, cycle spelled out, cycle through empty group) | #37 US14–17; #6 | `GraphBuilder.Build` → `GraphException.Problems`, `GraphProblem` | – |
| A5 | Builder is single use; a graph is immutable and can be run many times, sequentially or concurrently | #37 US18, US34 | `Graph` (IReadOnlyList<Node>) | – |
| A6 | Declaration order = depth-first pre-order, children in order added; used by scheduler, snapshot, summaries, display | #32 rec. #8; #37 | `Graph` enumeration, `Snapshot.Nodes` | #81/#82 (titles: start cost) kept the order [inferred] |
| A7 | Graph fixed once a run starts; mid-run expansion deferred, kept additive by four seams | #3; ADR 0001 | – | – |

### B. Dependencies and blocking

| # | Intent | Spec | API | Changed |
|---|---|---|---|---|
| B1 | *Requires* (met on success) and *after* (met on settle) | #37 US7–8; #6; ADR 0002 | `TaskNode/GroupNode.Requires/After`, `DependencyKind` | – |
| B2 | A dependency against a group covers every task beneath it; one declared on a group applies to every task beneath it; empty group met at once | #37 US9–10 | same | – |
| B3 | Requires/After take a collection of handles, so a gate shrinks with the list and is valid when empty; dependencies by handle, never string | #37 US11–12; ADR 0013 | `Requires(IEnumerable<Node>)` | – |
| B4 | Both kinds on one upstream → requires wins; exact duplicates collapse | #37 US13 | – | – |
| B5 | A failure blocks only tasks that require it, at once, in a cascade; each blocked task names the failed task; *after* never blocks; cancelled never blocks | #37 US27, US50; #46 US20; #7 | `NodeSnapshot.BlockedBy`, `Snapshot.Blocked` / `TryGetBlocked`, `BlockedTasks.Roots` | `TryGetBlocked` added later [inferred, #95/#96 titles] |
| B6 | Dependencies carry no data; a task may read the status of a node it depends on (or beneath one) | #37 US43; ADR 0002 | `TaskContext.StatusOf` | #139: status read from the published snapshot (mechanism only) |

### C. Statuses, roll-up and run outcome

| # | Intent | Spec | API | Changed |
|---|---|---|---|---|
| C1 | Seven forward-only statuses; waiting / earlier success / failure kind are data, not statuses | #7; ADR 0003; #37 | `NodeStatus`, `NodeStatusExtensions.IsSettled` | `IsSettled` added later |
| C2 | A group's status and counts derived from tasks beneath it (roll-up rules fixed); empty group succeeded from the start | #37 Lifecycle; #7 | `NodeSnapshot.Status/Counts`, `GroupSettled` | Counts became `TaskCounts` (#98 title, #103 F08) |
| C3 | Run outcome complete / incomplete / stopped; default exit codes 0/1/2; app owns the exit code | #37 US25; #46; #7 | `RunOutcome`, `RunOutcomeExtensions.ToExitCode` | #139 adds **Unrecorded** = 3 (Unshipped `RunOutcome.Unrecorded = 3`) |
| C4 | Final snapshot on the result; reporter errors on the result, never thrown | #37 US26, US30 | `RunResult.Snapshot/ReporterErrors`, `ReporterError` | #139 adds `RunResult.JournalError` |

### D. Task outcomes, progress, warnings, failures

| # | Intent | Spec | API | Changed |
|---|---|---|---|---|
| D1 | A task is an async delegate over a context; body started on the thread pool; no sync overload, timeouts or retry; tasks capture services (no DI) | #37 US33,35,44; ADR 0013 | `TaskBody`, `TaskContext` | #139: harness body runs on the scripted host (testing only) |
| D2 | Replaceable status text and count with optional total (progress); live only, never an event, frozen at settle | #37 US36–37, US64 | `SetStatusText`, `SetCount` | renamed from `Status`/`Count` (#103 F01); #139: progress is *sampled* |
| D3 | Warnings added live, kept on outcome whatever the status, never block | #37 US38; #3 | `AddWarning` | renamed from `Warn` (#103 F01) |
| D4 | Message (replace) and detail lines (append); line breaks normalised | #37 US39 | `SetMessage`, `AddDetail` | renamed from `Message`/`Detail` (#103 F01) |
| D5 | `throw ctx.Fail(...)` = reported failure; a recorded Fail is never lost; a foreign `ReportedFailureException` is unexpected | #37 US40–41; #32 rec. #9 | `TaskContext.Fail`, `ReportedFailureException`, `FailureKind` | kept by #103 ("decisions that stand") |
| D6 | Any escaped exception fails only that task as unexpected, with type and stack trace in detail | #37 US28 | – | – |
| D7 | Volume limit: first 100 warnings and 100 detail lines kept, rest counted; no event for an unkept warning | #37 US42; #32 rec. #6 | `NodeSnapshot.WarningsOmitted/DetailOmitted` | `NodeSnapshot.WarningCount` added later |
| D8 | Context safe from several threads; reports after settle (or after let-go) silently ignored | #37 US45; #46 US19 | – | #139: every report other than progress is an input applied in call order |
| D9 | Run's clock on the context for testable delays | #37 US46 | `TaskContext.TimeProvider` | – |

### E. Limits and max running tasks

| # | Intent | Spec | API | Changed |
|---|---|---|---|---|
| E1 | Name limits on tasks and groups; a task holds one slot of each of its own and its ancestors' limits from start to settle, waiting included | #37 US19, US47; #46 US32; ADR 0005 | `TaskNode/GroupNode.Limit` | – |
| E2 | Size limits and the max running tasks (default 16) in run options; unsized named limit or size < 1 is an error before the run; size for an unnamed limit ignored | #37 US20–22; #8 | `RunOptions.Limits`, `RunOptions.MaxRunningTasks`, `RunConfigurationException.Problems` | `Cap` → `MaxRunningTasks`, `Snapshot.Cap` → `RunningTasks` (#103 F21); `Problems` added (#103 F14) |
| E3 | Ready tasks start in declaration order; one that does not fit is passed over (no priorities, no fairness) | #37 US48–49 | – | #81/#82 made it linear [inferred, titles] |
| E4 | Reporters see each limit's size and use, held tasks | #37 US66; #60 US14 | `Snapshot.Limits`, `LimitUse`, `Snapshot.RunningTasks` | `LimitUse.IsFull` added since the alpha (Unshipped) [inferred source] |

### F. Ending a run early: stop, grace period, Ctrl+C

| # | Intent | Spec | API | Changed |
|---|---|---|---|---|
| F1 | App decides what asks for a stop; core hooks no signal itself | #46 US1–3 | `Run.Stop`, `CancellationToken` on `Runner.RunAsync/Start` | v0.1 `StopSignal` (Request/Requests) **removed** by ADR 0014 + ADR 0016 / #139 (Unshipped `*REMOVED*Dagline.StopSignal`) |
| F2 | A stop starts nothing new, *after* tasks included; signals running tasks' token; waits the grace period (default 30 s; zero and unlimited allowed; negative refused) | #46 US4–6,13–14; ADR 0004 | `RunOptions.GracePeriod`, `TaskContext.CancellationToken` | – |
| F3 | A second stop ends the grace period | #46 US7; #8 | – | **Dropped**: ADR 0014 "Only the grace period running out ends the wait; nothing else does"; Unshipped removes `GraceEndReason` (`SecondStop`) |
| F4 | Tasks still running at grace end are cancelled with a fixed message and let go; RunAsync returns even if a body never does; later reports ignored; later checkpoint save throws | #46 US11, US19; #32 rec. #1; #53 US33 | `GraceEnded` (was `StoppedWaiting`, #103 F07) | – |
| F5 | A cancellation escaping after a stop = cancelled; Fail still wins; a task that finishes despite a stop keeps its real status | #46 US15–17 | – | – |
| F6 | Stopped outcome when a stop applied and a task did not succeed; complete if all succeeded | #46 US9–10 | – | also applies to drain (ADR 0014) |
| F7 | A stop before the run starts starts nothing | #46 US8 | – | now: token already cancelled (docs `running-and-stopping.md:269`) |
| F8 | Stop facts in the snapshot: requested at, grace period, deadline; who asked (app or Dagline) | #46 US39; #53 US45 | `Snapshot.Stop`, `StopState`, `StopRequested.By`, `StopRequester` | – |
| F9 | Ctrl+C hook in one call: 1st press = stop, 2nd = end grace, 3rd not swallowed (process ends); dispose unhooks | #60 US8, US28 | `ConsoleStop.Hook(Run)` | Moved Spectre → core (#103 F05); SIGTERM added (#103 F20); now attaches to a run and 1st press **drains**, 2nd/SIGTERM stops, after that nothing swallowed (ADR 0014/0016; `terminal-ui.md:136-141`) |
| F10 | (not v0.1) Drain: start nothing new, do not tell tasks, wait however long | – | `Run.Drain`, `DrainRequested`, `Snapshot.Drain`, `DrainState` | Added by #92 / ADR 0014, then made a call on the run (ADR 0016) |

### G. Waiting on external systems

| # | Intent | Spec | API | Changed |
|---|---|---|---|---|
| G1 | A waiting marker (not a status) with start time and text; one begin/end per wait however scopes overlap; slots kept | #46 US29–32, US40–41; #9; ADR 0003 | `TaskContext.BeginWaiting`, `WaitingChanged`, `NodeSnapshot.WaitingSince/WaitingText/IsWaiting` | `Waiting` → `BeginWaiting` (#103 F02); `IsWaiting/IsWorking`, `Snapshot.Waiting/Working` added later [inferred #95/#96] |
| G2 | Wait helper: check at once, then fixed interval from end of check, on the run's clock; no deadline/backoff; ends at once on stop; throwing check fails the task; `Fail` inside a check = reported | #46 US21–28; #9 | `TaskContext.WaitUntilAsync` | renamed from `WaitUntil` (#103 F02); #139 drops `ConfigureAwait(false)` inside |
| G3 | Trigger-or-re-attach via checkpoint; trigger-then-crash window documented, not closed | #53 US50; #9 | docs `waiting-on-external-systems.md` | – |

### H. Reporters, events, snapshot, plain text

| # | Intent | Spec | API | Changed |
|---|---|---|---|---|
| H1 | Reporters given in options; events in one order for all, causes before effects (fixed order within a step); one call at a time each | #37 US29, US59–60; #11; ADR 0010 | `RunOptions.Reporters`, `IReporter.OnEventAsync`, `RunEvent` and subtypes | #139 says event set, step order and snapshot-with-event do not change |
| H2 | Each event carries enough to print a line; the snapshot as of that event is handed with it | #37 US61–62; #32 rec. #10 | `TaskStatusChanged.Node`, … | events made non-positional, internal ctors (#103 F03) |
| H3 | Live snapshot source from the first event, so progress can be shown on a timer | #37 US63; #32 rec. #7 | `RunStarted.Source`, `ISnapshotSource.Current`; `Run.Current` | #139: `Run` implements the source; app can read it too (v0.1 said app had none) |
| H4 | Summary queries on the snapshot in declaration order (counts, failed, blocked with roots, warnings, cancelled, never reached, set-aside, earlier successes) | #37 US65,67; #46 US42; #53 US43–44 | `Snapshot.Counts/Failed/Blocked/Cancelled/NeverReached/WithWarnings/WarningCount/SetAside/EarlierSuccesses` | `EarlierSuccesses` added #103 F16; `WithWarningsInThisRun` and `EarlierSuccessesWithWarnings` added beside `WithWarnings` since the alpha (Unshipped; `WithWarnings` not removed) |
| H5 | The run never waits for a reporter while tasks run; one that throws is dropped and recorded; run waits at its end for reporters | #37 US68–70; ADR 0010 | `RunResult.ReporterErrors` | v0.1: end wait unbounded, ended by a stop request (#46 US12). **Changed** by #139: `RunOptions.ReporterWait` (default 30 s) and token no longer involved (#154 title) |
| H6 | Plain-text reporter: fixed UTC timestamped line formats, one line per blocked cascade, warning lines, group lines, idle counts line once a minute, stop/wait lines, journal lines, summary | #37, #46, #53 reference outputs | `PlainTextReporter(TextWriter, TimeProvider?)` | #103 F18: plain-text output declared *not* stable |
| H7 | Dagline never writes to the console itself | #37 US32 | – | exception: `ConsoleStop` hooks but writes nothing (#103 F05) |

### I. Journals

| # | Intent | Spec | API | Changed |
|---|---|---|---|---|
| I1 | Three explicit choices: new (in a named directory, with description), continue by id, none; Dagline never picks, no default directory | #53 US1–5; ADR 0007 | `Journal.New/Continue/None`, `RunOptions.Journal` (required) | #139 adds a durability parameter |
| I2 | Generated, sortable, collision-free id `yyyyMMddTHHmmssZ-xxxxxx`; id/description/run number in the snapshot | #53 US6–7; #32 | `Snapshot.Journal`, `JournalInfo`; `Journals.IsValidId` | `IsValidId` added (#103 F13) |
| I3 | Continue keeps earlier successes with whole outcome, runs everything else (failed, blocked, cancelled, never reached, cut off) | #53 US14–16; ADR 0008 | `NodeSnapshot.IsEarlierSuccess`, `Snapshot.EarlierSuccesses`, `TaskCounts.EarlierSuccesses` | per-group earlier-success counts folded into `TaskCounts` [inferred #98] |
| I4 | Set-asides: only *after* sets aside an earlier success; spreads through after not requires; stays aside until the task succeeds again | #53 US17–19; ADR 0008 | `Snapshot.SetAside` | – |
| I5 | Graph and journal may differ: never an error; missing paths untouched; two journal-path counts | #53 US20–22; #12; ADR 0011 | `Snapshot.JournalPathsNotInGraph`, `…Unsucceeded` | – |
| I6 | Continue a finished journal and with different sizes with no special case | #53 US23–24 | – | – |
| I7 | List journals without a graph: ending (complete/incomplete/stopped/in use/died), finished, counts by last status, runs, user/machine | #53 US8–10; #32 rec. #3 | `Journals.ListAsync` → `JournalListing`, `JournalSummary`, `JournalRunSummary`, `JournalEnding` | v0.1: listing **throws** on an unknown format (#53). **Changed** by #103 F15: `Unreadable` list, no throw; `Finished` → `IsFinished`, Counts → `TaskCounts` (F08) |
| I8 | Delete by id, refused while in use; Dagline never deletes or expires | #53 US11–12 | `Journals.DeleteAsync` | – |
| I9 | Typed exceptions before any run exists: in use, not found, cannot open, unknown format | #53 US13 | `JournalInUseException`, `JournalNotFoundException`, `JournalAccessException`, `JournalFormatException` | `JournalOpenException` → `JournalAccessException`; `Id`/`Directory` added (#103 F09, F14) |
| I10 | Exclusive lock held for the run (`<id>.lock`), a second process refused | #53 US38 | – (docs `journals.md` "Holding a journal") | – |
| I11 | Durability: every settle flushed to disk before dependents start / event published; checkpoint flushed before save returns; header, directory entry and set-asides flushed before any task starts | #53 US36, file rules; ADR 0009; #5 | – | #139 adds the weaker choice `JournalDurability.HandedToOperatingSystem` (#141 title); ADR 0015: a body starts only once its task-started entry is written |
| I12 | Killed process: a cut-short last line is dropped and the file trimmed; journal opens normally | #53 US37, US47 | – | – |
| I13 | Readable append-only JSON Lines text, versioned header; not a stable format in v0.1 | #53 US39; ADR 0009 | – | #103 F18: later versions must read every earlier format (now a promise) |
| I14 | A journal write that fails: Dagline stops the run itself (`By = Dagline`), writes nothing more, ends with an error; `RunAsync` throws `JournalWriteException` with the final snapshot; listing shows died | #53 US40–41 | `JournalWriteException.Snapshot`, `StopRequester.Dagline` | **Changed** by #139: the run ends **Unrecorded** (exit 3), nothing thrown; `RunEnded.Error`/`Outcome?` replaced by `Outcome` + `JournalError` (Unshipped); exception thrown only to a failed checkpoint save. Also v0.1 "after Dagline stops, any app request lets go" dropped by ADR 0014 |

### J. Checkpoints

| # | Intent | Spec | API | Changed |
|---|---|---|---|---|
| J1 | Save/read/clear a small opaque text (≤ 4,096 UTF-8 bytes, refused at the call); on disk before save returns; kept until success; private (never in an event or snapshot) | #53 US26–31, US35; ADR 0006; #9 | `TaskContext.Checkpoint`, `SaveCheckpointAsync`, `ClearCheckpointAsync` | #139: save completes when on disk and reads its own token at the call only; it no longer blocks the calling thread |
| J2 | Save during the grace period succeeds; save after let-go or settle throws | #53 US32–33 | – | – |
| J3 | Works with `Journal.None`, held in memory | #53 US34 | – | – |

### K. Subsets

| # | Intent | Spec | API | Changed |
|---|---|---|---|---|
| K1 | A subset is a smaller graph the app builds; no selection concept; a gate is a dependency on a group; one journal per subset told apart by description; parallel operators fully independent | #12; ADR 0011; #53 US25, US49 | docs `running-part-of-the-work.md` | – |

### L. Terminal display (`Dagline.Spectre`)

| # | Intent | Spec | API | Changed |
|---|---|---|---|---|
| L1 | One call gives the right reporter: display only when stdout is a terminal accepting ANSI; stdin and CI ignored; force either | #60 US1–4 | `SpectreReporter.Create(SpectreOptions)`, `DisplayMode` | `Auto(plainText, options)` → `Create(options)` + `SpectreOptions.PlainText` (#103 F06, #109) |
| L2 | Own drawing loop on the alternate screen, 4 redraws/s on a clock, nothing wraps or scrolls; repaint on resize and at least every 5 s (stray-line wipe) | #60 US25, US38–39; ADR 0012; #4, #13 | `SpectreOptions.TimeProvider/Console` | – |
| L3 | Dashboard panes: header (journal, %, elapsed, bar, counts with earlier apart, max running tasks/limits full/held), groups strip, working, waiting (longest first), problems (failures newest first, cancelled, latest three warnings) | #60 US11–24 | – | banner now also for drains (`terminal-ui.md:63,150`) |
| L4 | Stop banner with countdown; says when Dagline asked | #60 US26–27 | – | second-Ctrl+C wording now "to stop" after a drain |
| L5 | Summary on the ordinary screen, same content as plain text, no exit code | #60 US29–36; #32 rec. #4 | – | – |
| L6 | Small terminals: header only below 60×15; ASCII glyph set on request | #60 US5, US37; #32 | `SpectreOptions.Ascii` | – |
| L7 | Drawing failure restores the terminal, one line, continues as plain text; terminal restored on every controlled way out | #60 US40–41 | – | – |
| L8 | Core stays free of Spectre.Console | #60 US10; AGENTS.md | – | – |

### M. `Dagline.Testing`

| # | Intent | Spec | API | Changed |
|---|---|---|---|---|
| M1 | Single-task harness: a real run through the public API, returns the outcome (status, failure kind, message, detail, warnings, waited); body exception → failed outcome | #70 US1–6; #27 | `TaskHarness.For`, `RunAsync`, `TaskOutcome` | `TaskOutcome` gains `StatusText`, `WaitingText`, `Checkpoint`; `For` gains `checkpoint` seed, `clock` → `timeProvider` (#103 F17, F08); run methods gain a token since the alpha (Unshipped) [inferred source: ADR 0014 token convention] |
| M2 | Run again continuing its own temporary journal (re-attach test); earlier success not re-run; dispose deletes the directory | #70 US7, US15, US19 | `TaskHarness.DisposeAsync` | – |
| M3 | Run until waiting, then stop; fast path that settles first returns | #70 US16–17, US20 | `TaskHarness.RunUntilWaitingThenStopAsync` | v0.1 never-ending clock → snapshot-deciding clock (#93, comment on #70) → scripted run pumping a clock (#139/#155) |
| M4 | Instant clock: every delay ends at once, time jumps; fixed start instant, UTC; guard (default 7 days fake time) throws `ClockGuardException`, never hang/crash; usable in any run | #70 US8–14 | `InstantClock`, `ClockGuardException` | #139: instant clock fires timers on the thread pool, so it cannot make a scripted run exact |
| M5 | Package depends on `Dagline` only, public API only, no test framework | #70 US21–23; AGENTS.md | – | #139 adds a public host seam to `Dagline` for it (`IRunHost`, `Run.Start(graph, options, host, token)`, ADR 0015) and `ScriptedRun` (not v0.1) |

### N. Acceptance sample and CI

| # | Intent | Spec | API | Changed |
|---|---|---|---|---|
| N1 | Batch sample: shards × tenants (10×75 ≈ 1,500 tasks), gate on shard groups, *after* report using `StatusOf`, limits per shard + scheduler, three files, fakes (entity store; job scheduler that refuses a double trigger) | #74; #30 | `samples/Dagline.Samples.Batch` | – |
| N2 | Faults `validate`, `poll`, `job`; journal policy (newest unfinished with same description; `--new`; never prompts; in use → 64) | #74 | – | – |
| N3 | Exit codes 0/1/2 from outcome, 64 bad option/graph/options/journal open, 70 journal write failure | #74 | `Program.cs:175,183` | **70 gone**: sample returns `ToExitCode()` (0–3) and 64 (`Program.cs:173-183`, README line 40) — from #139 Unrecorded |
| N4 | Three CI runs on one journal on all three OSes, exit codes 1, 1, 0 | #74; #30 | `.github/workflows/ci.yml:50-70` | – |
| N5 | Three harness tests on the sample's own task methods; #77 criterion: "There are exactly these three tests" | #74; #77 | `samples/Dagline.Samples.Batch.Tests` | now **4** `[Test]` in `BatchTasksTests.cs` (grep count) [verified]; AGENTS.md says four; fourth probably from #112 "A harness that shows what the operator saw" [inferred, title] |
| N6 | README with four things to try | #74 | `samples/Dagline.Samples.Batch/README.md` | see Observation O2 |
| N7 | Basic sample = the Getting started code; CI runs it once redirected, expects 0 | #60 | `.github/workflows/ci.yml:48` | – |

### O. Docs site

| # | Intent | Spec | API | Changed |
|---|---|---|---|---|
| O1 | Articles in fixed nav order, each owned by the slice that lands its feature; glossary page; generated API reference for all three packages | #31; #32 rec. #16; each slice | `docs/articles/toc.yml` (14 entries incl. Contributing and Glossary) | `compatibility.md` added by #103 F18 / #113 [inferred, title] |

## Observations

- **O1 [verified]** The v0.1 intent has been substantially renamed but mostly kept. Of the areas above, the intent that was *changed* rather than
  renamed is concentrated in four places: ending a run early (F1, F3, F9: StopSignal → token + Run.Stop, drain added, second stop no longer ends
  the grace period), a failed journal write (I14: exception → Unrecorded outcome), the end-of-run reporter wait (H5: stop-ended → timed option),
  and the harness's stop-at-wait clock (M3: changed twice, #93 then #139). Everything else is a rename or an addition.
- **O2** [verified] `samples/Dagline.Samples.Batch/README.md:69` (walk-through 3) says "press Ctrl+C once. The display shows the stop, the
  waiting job tasks are cancelled, and the run exits with 2." [verified] The sample hooks `ConsoleStop.Hook(run)` (`Program.cs:167-169`), and
  its own comment there and the docs (`terminal-ui.md:138-139`, `running-and-stopping.md:220-221`) say the first Ctrl+C *drains*: tasks are not
  told, and the run waits for them however long they take. [inferred] The README's step 3 therefore describes the pre-ADR 0014 behaviour (one
  press = stop) and is stale. I did not check in code what a drained waiting job task does.
- **O3** [verified] Both v0.1 hand-check tickets are OPEN with **0 comments** (`gh issue view 69|79 --json state,comments`): #69 "Check the
  display in a real terminal" and #79 "Walk through the sample in a real terminal". #69's checklist still reads "One Ctrl+C shows the stop
  banner…", "Two Ctrl+C presses end the wait at once" and "A third Ctrl+C … ends the process"; #79's reads "One Ctrl+C shows the stop banner and
  the waiting tasks end cancelled". All four describe Ctrl+C semantics that ADR 0014 has since changed (first press drains; only the grace period
  ends the wait). [inferred] No recorded hand verification exists for the display or the README walk-through, and both checklists are stale.
- **O4 [verified]** A v0.1 rule that moved from "never" to "yes": #70/#3 said `Dagline` gains no public member for `Dagline.Testing`. #139
  added `IRunHost` and `Run.Start(..., IRunHost, ...)` (Unshipped) as an ADR-named seam (ADR 0015); AGENTS.md records the exception.
- **O5 [verified]** A v0.1 rule that moved from "app has no in-flight snapshot" (#32 rec. #7, #37) to "app holds the run and reads `Run.Current`"
  (ADR 0016).
- **O6 [verified]** v0.1 listing threw on one unreadable journal (#53); #103 F15 made one bad file never stop a listing.

## Design constraints stated only in children (not in the parent specs' public surface)

[verified, acceptance criteria text] These are internal factoring rules the v0.1 tickets set. They matter for a consolidation review because
each is a "one home" rule:

- #41: "The catch-all exists at one place only: where a task body is invoked."
- #45: "Duration and count formatting each have one home in the core package."
- #57: "The listing and a continuing run fold a journal's entries with the same code." (also #53 "Where it lives")
- #61: "Building a frame is an internal module that knows nothing of the terminal, driving the terminal is another, and neither is public."
- #65: "Which glyph stands for a status has one home, used by the frame and the summary."
- #37 Lifecycle: questions asked of a status (is it settled, does it meet a dependency of a kind) "have one home each".

Whether the code still honours them is not checked here.

## Requirements with no trace found (possibly unimplemented — inferred)

Searched as described under "How this was gathered": the 182-name surface diff (all accounted for) and the 127 docs term/article pairs (all
hit). On that evidence every v0.1 public member and docs clause has a trace, renamed or changed as recorded above. What remains:

- **Display hand check (#60 "Checked by hand before this slice closes", #69)**: #69 open, no comments. Possibly never done — inferred.
- **README walk-through hand check (#74, #79)**: #79 open, no comments; README step 3 likely stale (O2).
- "Has a trace" means documented or on the public surface. No source was read and no test run, so this list says nothing about whether
  behaviour matches.

## What I did not cover

- Child ticket bodies beyond their acceptance criteria and comments (except #69, #77, #79, read in full), and wayfinder bodies (#4–#31).
- Whether each documented behaviour is actually implemented (no source read, no tests run).
- Issues #81–#158 beyond their titles, except #103 and #139.
