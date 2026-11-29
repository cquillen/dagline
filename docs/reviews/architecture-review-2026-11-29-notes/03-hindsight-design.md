# Step 3: hindsight design (written from requirements, ADRs, glossary and step 1 only; before any step 4-9 result)

Knowing everything Dagline must do (01a/01b capability lists, ADRs 0001-0016, GLOSSARY.md), this is the design I would choose today.
Proportionate: three packages, no new frameworks, no DI, no abstraction without two implementations, a test seam or an ADR.

## Modules (src/Dagline: one public namespace `Dagline`, internal code in folders by module)

| Module | One-sentence responsibility |
|---|---|
| **Graph** | Lets the app build a graph from handles and validates it once into an immutable, indexed form (task ordinals, ancestors, flattened limits, dependency lists, declaration order). |
| **Rules** | Answers every question asked of the closed sets and the graph, as pure functions: is a status settled, is a dependency of a kind met, the blocked cascade, the roll-up, the run outcome, the set-aside rule, whether a ready task's slots fit. |
| **Engine** | Owns one run: the step core reduces (state, input) to ordered effects; the loop takes inputs from the inbox and carries the effects out through the host; the `Run` handle posts drain/stop and exposes the current snapshot. |
| **Task side** | The `TaskContext` a body receives: turns kept reports into inputs, and writes progress and counts beyond the kept into the task's own sample (ADR 0015 rule 3). |
| **Journal** | The journal file and format: one entry codec (JSON line <-> entry), append + flush per durability, lock file, cut-line trim, ONE fold used by continue and by listing; `Journals` listing/delete. |
| **Read model** | The snapshot types, the events, `IReporter`/`ISnapshotSource`, and ONE snapshot builder that turns engine state + samples into a snapshot, sharing structure between snapshots and deferring work until an event is published (ADR 0015 consequence). |
| **Reporter delivery** | One queue per reporter, delivery in order on the host, dropping on throw, the end-of-run reporter wait. |
| **Plain text** | The plain-text reporter (lives in core so a no-UI app needs only `Dagline`); its own wording. |
| **Console stop** | Turns Ctrl+C/SIGTERM into a drain or a stop on a run that exists. |
| `Dagline.Spectre` | The display: frame building (pure, from snapshot + size) apart from terminal driving; fallback to plain text; summary. |
| `Dagline.Testing` | Scripted run on the public host seam; task harness built on it; instant clock. |

## Dependency direction
Graph <- Rules <- Engine. Engine -> Journal (writes through a narrow internal writer with two real implementations: a file and none/in-memory),
Engine -> Read model (builds snapshots and events), Engine -> Reporter delivery. Task side -> Engine only through the inbox and its own sample.
Read model depends on Graph + Rules (roll-up), never on Engine. Plain text and Spectre depend only on the public Read model.
Journal depends on Graph only for paths (reconciliation is in Rules/Engine, not in the file code). Nothing depends on Plain text or Console stop.

## Core domain types (glossary names)
Graph, Node, Task, Group, Path (+ Segment), Dependency (kind Requires/After), Limit, Slot, max running tasks, Status (7), Roll-up (TaskCounts),
Outcome (message, detail, warnings, failure kind), Run, Step, Input, Effect, Drain, Stop, Grace period, Run outcome (4), Progress, Waiting,
Host, Scripted run, Checkpoint, Reporter, Event, Snapshot, Dropped, Reporter wait, Journal, Earlier success, Set-aside, Durability, Description.
One internal "task state" record per task in the engine (status, outcome, slots held, checkpoint) is the single mutable home; snapshots are views of it.

## External surface as it should be
- `GraphBuilder` -> `Graph`; node handles with `Requires/After/Limit`; `NodePath`.
- `RunOptions` (record): journal choice (`Journal.New/Continue/None` with durability), limit sizes, max running tasks, grace period, reporter wait,
  clock, reporters. Validated once into internal settings; problems aggregated in `RunConfigurationException`.
- `Runner.RunAsync(graph, options, token)` and `Runner.Start(...) -> Run` (`Drain`, `Stop`, `Current`, `Result`). Host seam `IRunHost` public for Dagline.Testing only (ADR 0015).
- `TaskContext`: progress, warnings, message, detail, `Fail`, waiting + wait helper, checkpoint, `StatusOf`, token, clock.
- `RunResult` (outcome, snapshot, reporter errors, journal error) and `RunOutcome.ToExitCode` (0-3 stable).
- Events: a closed, small set, each carrying what is needed to print a line, with the snapshot as of that event.
- Snapshot: answers by rules the core owns only (CODING_STANDARDS "Smallest surface").
- `Journals.ListAsync/DeleteAsync/IsValidId`; typed journal exceptions before a run exists.
- File format: versioned JSON lines; every later release reads every earlier version (compatibility fixtures).
- Exit codes 0/1/2/3.

## One canonical approach per recurring concern
| Concern | Canonical approach |
|---|---|
| Error handling | Before a run: throw typed exceptions at the boundary (`ThrowIf`, `GraphException`/`RunConfigurationException` aggregate problems, journal exceptions). During a run: never throw to the app; failures become outcomes / `RunResult` errors. One catch-all where a body is invoked, one around the loop, the documented consumer-code catches. |
| Data access | Only the journal: one file type, one codec, one fold. No file-system abstraction (journals are real files in tests). |
| Validation | Glossary value types (`NodePath`, segment, `LimitName`) validate once; options validate once into settings. |
| Mapping | Engine state -> snapshot by one builder; entry <-> JSON by one codec; outcome <-> journal entry in one place. |
| Configuration | `RunOptions`/`SpectreOptions` records only; no env/config reading in the library. |
| Logging/diagnostics | None in the library; reporters and the journal are the diagnostics. |
| Dependency registration | None (ADR 0013); composition in `Runner.Start`. |
| Async/cancellation/concurrency | One loop per run; posting never blocks; `ConfigureAwait(false)` except the documented host-resume sites; token last; no locks outside the inbox and samples. |
| Time | `TimeProvider` from options; the loop reads it once per input; nothing else under src reads time (BannedSymbols). |
| Test structure/data | Whole runs via the public API; ordered scenarios via `ScriptedRun`; effect order via `StepCore` (ADR-sanctioned exception); one recording reporter, one held-body helper built for scripted runs, one temp-journal helper; no hand-built snapshots. |
| Naming/folders | Glossary terms; folders = the modules above; test files named after glossary capabilities. |

## Test architecture
- Seams: (1) public API whole run with `InstantClock` where time is not the subject; (2) `ScriptedRun` for any order-dependent behaviour (stop, drain, grace, limits,
  reporter lag); (3) `StepCore` effect lists for effect order the ADRs require; (4) journal compatibility fixtures for the file format; (5) forced display over a scripted console for frames.
- Levels: each behaviour at one level. Rules are pinned by whole runs (repo rule), not by unit tests of internals, except the slot-try cost guard.
- One shared support library: one recording reporter (optionally held), one paused/held body for scripted runs, `QuickJournal` (handed-to-OS) as the default
  journal for tests not about durability, `TemporaryDirectory`, journal-write failure hook, console press hook. Helpers used by one project live in that project.
- Plain-text wording asserted only in tests whose subject is the plain-text reporter; other tests assert on events and snapshots.

## Open choices I made on purpose
- Plain-text reporter stays in core (rejected: a separate package, since a no-UI app would then need two packages for basic output).
- Journal writer gets an internal interface (file vs none) only if both implementations exist; otherwise a nullable/none object.
- No separate "Rules" assembly or namespace: a folder of static pure types is enough (rejected: more projects, no boundary to protect).
