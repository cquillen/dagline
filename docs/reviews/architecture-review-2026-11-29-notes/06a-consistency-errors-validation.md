# 06a: Consistency of recurring concerns (errors, validation, mapping, configuration, diagnostics, naming)

Scope: every `*.cs` under `src/` (147 files: `src/Dagline` 113, of which 15 in `Loop/`; `src/Dagline.Spectre` 25; `src/Dagline.Testing` 9), plus the
`PublicAPI.*.txt` files and `BannedSymbols*.txt`. Snapshot e400198. Searched with `grep -rn --include=*.cs` from the snapshot root; comment lines
(`///`) filtered out where a pattern also matches prose. Every count below comes from those greps unless marked [inferred].

## 1. Error handling and failure reporting

### 1.1 `throw` sites, by type
Pattern: `grep -rn --include=*.cs -E "throw\b" src`, minus `///` lines; plus `new [A-Za-z]+Exception\(` not preceded by `throw` (exceptions made to be
thrown or delivered elsewhere). [verified]

| Exception type | Throw sites | Where |
|---|---|---|
| `ArgumentNullException` / `ArgumentException` / `ArgumentOutOfRangeException` via BCL `ThrowIf*` | 60 calls (see section 2) | all three packages |
| `ArgumentException` hand-written | 4 | `Arguments.cs:16`, `Graph.cs:147`, `JournalId.cs:41`, `TaskContext.cs:439` (checkpoint over 4 KB) |
| `ArgumentOutOfRangeException` hand-written | 7 | `Journal.cs:154` (`ThrowIfUndefined(durability)`), switch defaults: `RunOutcomeExtensions.cs:23` (public), `JournalSummary.cs:84`, `NodeStatusRules.cs:13`, `PlainTextLines.cs:132`, `Spectre/StatusMark.cs:38`, `Spectre/Summary.cs:38` |
| `UnreachableException` (switch default) | 1 | `DependencyKindRules.cs:32` |
| `InvalidOperationException` | 7 + 1 factory | `GraphBuilder.cs:120` (builder used after Build), `Loop/StepCore.cs:272`, `:906` (internal invariants), `Slots.cs:117`, `TaskInstance.cs:121`, `:372`, `Testing/ScriptedRun.cs:300`; factory `Loop/CheckpointSave.cs:34` `RefusalOf` (save refused) |
| `NotSupportedException` | 6 | `WatchedFileStream.cs:27,31,32,54,56,58` (Stream contract; sanctioned by SOLID/Liskov rule) |
| `KeyNotFoundException` | 1 | `Snapshot.cs:258` (indexer by path) |
| `FormatException` | 1 | `NodePath.cs:62` (`Parse`) |
| `TimeoutException` | 1 | `Testing/ScriptedRun.cs:226` |
| `ObjectDisposedException.ThrowIf` | 1 | `Testing/TaskHarness.cs:209` |
| `IOException` (made by `Failed(...)`) | 2 | `DirectoryEntries.cs:30,37` |
| `OperationCanceledException` (made, not thrown) | 2 | `Loop/HostedDelivery.cs:231,232` (carried in a `ReporterError`) |
| rethrow | 2 | `PlainTextReporter.cs:158` (`throw;`), `WatchedFileStream.cs:40` (`throw failure;`, the injected write failure) |
| `GraphException` | 1 | `GraphBuilder.cs:104` |
| `RunConfigurationException` | 1 | `RunSettings.cs:38` |
| `JournalAccessException` (9 internal static factories) | 10 | `JournalFile.cs:126,193,228,251,278,304`; `Journals.cs:155,174,182`; `JournalLock.cs:78` (two factories in one ternary) |
| `JournalFormatException` | 3 | `JournalFile.cs:349,352,365` |
| `JournalInUseException` | 1 | `JournalLock.cs:74` |
| `JournalNotFoundException` | 2 | `JournalFile.cs:273`, `JournalLocation.cs:50` |
| `JournalWriteException` | 0 thrown; 1 made | `Loop/RunLoop.cs:241`, handed to the saving task through `CheckpointSave.Refuse` (a `TaskCompletionSource`) |
| `ReportedFailureException` | 0 thrown in src; 1 made | `TaskContext.cs:247` (`Fail` returns it for the body to throw) |
| `ClockGuardException` | 1 | `Testing/InstantClock.cs:121` |

### 1.2 Public exception types and whether they are thrown [verified]
`grep -rn -E "(public|internal).*class [A-Za-z]+Exception\b" src`: 10 types, all public.

| Type | Base | Construction | Reached by app how | Residue? |
|---|---|---|---|---|
| `DaglineException` | `Exception` | 3 **public** ctors, unsealed | 0 direct throws (base type); caught by type at `Journals.cs:68`; type of `UnreadableJournal.Exception` | no (base by design) |
| `GraphException` | Dagline | internal ctor | thrown by `GraphBuilder.Build` | no |
| `RunConfigurationException` | Dagline | internal ctor | thrown by `Run.Start` via `RunSettings.From` | no |
| `JournalAccessException` | Dagline | private ctor + 9 internal static factories (`DirectoryNotCreated`, `DirectoryNotListed`, `LockNotOpened`, `LockNotOpenedOrCreated`, `FileNotOpened`, `FileNotCreated`, `FileNotRead`, `FileNotDeleted`, `HeaderNotWritten`); all 9 used | thrown at start / list / delete | no |
| `JournalFormatException` | Dagline | internal ctor | start / list | no |
| `JournalInUseException` | Dagline | internal ctor | start / delete | no |
| `JournalNotFoundException` | Dagline | internal ctor | start / delete | no |
| `JournalWriteException` | Dagline | internal ctor | never thrown by Dagline code; faults the `Task` returned by `SaveCheckpointAsync` | no (delivered, not thrown) |
| `ReportedFailureException` | **`Exception`** | internal ctor | returned by `TaskContext.Fail`; thrown by the consumer's body | no |
| `ClockGuardException` (Testing) | **`Exception`** | internal ctor | thrown from `InstantClock.CreateTimer` | no |

Observations:
- No public exception type has zero creation sites. [verified]
- Exception construction uses 3 styles: internal constructor (7 types), private constructor + named static factories (1: `JournalAccessException`),
  and a method that returns the exception for someone else to throw/deliver (`TaskContext.Fail`, `CheckpointSave.RefusalOf`, `DirectoryEntries.Failed`,
  `HostedDelivery.Cancelled`: 4 sites). [verified]
- `DaglineException.cs:3-9` documents it as "the base of every exception that Dagline itself throws" (argument errors excepted). Not so: Dagline
  also throws `InvalidOperationException` at public members (`GraphBuilder` after `Build`, `TaskContext` checkpoint calls), `KeyNotFoundException`
  (`Snapshot[path]`), `FormatException` (`NodePath.Parse`), and the two public types `ReportedFailureException` and `ClockGuardException` derive from
  `Exception`, not `DaglineException`. [verified]
- A reported failure is not recognised by exception type: `RunLoop.RunBodyAsync` (`Loop/RunLoop.cs:322`) turns *every* escape into
  `TaskOutcome.UnexpectedFailure`, and `TaskInstance.cs:145` overrides it with `TaskOutcome.ReportedFailure` when `Fail` had set `_failureReported`.
  `ReportedFailureException` is never caught or type-tested anywhere in src (grep `ReportedFailureException` outside its file: 2 hits, both in
  `TaskContext.cs`). [verified]
- Switch defaults over closed enums use two styles: `ArgumentOutOfRangeException` (6, of which 5 are internal and unreachable from a consumer) vs
  `UnreachableException` (1). [verified]

### 1.3 `catch` sites, by caught type
Pattern: `grep -rn --include=*.cs -E "^\s*catch\b" src` (38 hits; `\}\s*catch` and bare `catch\s*$|catch\s*\{`: 0 more). [verified]

**Catch-all, unfiltered `catch (Exception ...)`: 13 sites.** No bare `catch` exists.

| Site | What it wraps | Sanctioned? |
|---|---|---|
| `Loop/HostedDelivery.cs:172` | reporter's `OnEventAsync` → `ReporterError` | yes (consumer code, recorded) |
| `Loop/RunLoop.cs:165` | the whole loop → faults `Run.Result` | yes (around the run's loop) |
| `Loop/RunLoop.cs:322` | task body → `TaskOutcome.UnexpectedFailure` | yes (consumer code, recorded) |
| `Loop/RunLoop.cs:352` | `TimeProvider.CreateTimer` for grace period / reporter wait | yes (run's clock timers) |
| `Loop/RunLoop.cs:382` | timer `Dispose`, dropped | yes (clock timer disposal) |
| `Loop/RunLoop.cs:399` | journal `Dispose` while the loop faults | yes (journal close on loop fault) |
| `PlainTextReporter.cs:153` | app's `TextWriter`; stops the idle line then `throw;` | borderline: consumer code, but cleanup-and-rethrow rather than "record"; not named in the standard [verified code, judgement inferred] |
| `PlainTextReporter.cs:266` | app's `TextWriter` in a timer callback; captured for the next event | yes in spirit (consumer code, recorded later); not named explicitly |
| `TaskOutcome.cs:86` | reading `Message` / `StackTrace` of the consumer's exception (virtual members) | yes in spirit (consumer code); not named explicitly |
| `Spectre/Display.cs:45` | console draw → fall back to plain text | yes (Spectre console writes) |
| `Spectre/Display.cs:102` | console draw in the redraw timer | yes (Spectre console writes) |
| `Spectre/Display.cs:108` | outer: plain-text writer during fallback in timer callback, captured | yes in spirit (consumer `TextWriter`) |
| `Spectre/Display.cs:167` | `LeaveAlternateScreen`, dropped | yes (Spectre console writes) |

**`catch (Exception x) when (...)` (named through a filter): 13 sites.** 12 use `FileSystemFailure.Is`/`IsMissing` (the one predicate for
"file-system failure", `FileSystemFailure.cs`): `JournalFile.cs:124,191,225,249,270,275,302`, `JournalLock.cs:76`, `Journals.cs:64,153,180`,
`Loop/RunLoop.cs:256`. 1 uses a type list: `Journals.cs:135` (`failed is JournalNotFoundException or JournalInUseException or JournalAccessException`).

**Specific types: 12 sites.** `ConsoleStop.cs:116` (`PlatformNotSupportedException`), `JournalFile.cs:209` (`JournalInUseException`),
`JournalFile.cs:220` (`IOException when File.Exists`), `JournalFile.cs:381` (`JsonException`), `JournalLock.cs:53` (`JournalInUseException`),
`JournalLock.cs:57` (`JournalAccessException when inner is missing`), `JournalLock.cs:72` (`IOException when IsClaimedElsewhere`),
`Journals.cs:68` (`DaglineException when is JournalFormatException or JournalAccessException`), `Journals.cs:172,176` (`DirectoryNotFoundException`),
`Testing/ManualHost.cs:59` (`AggregateException`), `Testing/RealTimeLimit.cs:57` (`TimeoutException`).

Observations:
- "Catch one of several Dagline types" is written two ways in one file: `catch (DaglineException e) when (e is A or B)` (`Journals.cs:68`) vs
  `catch (Exception e) when (e is A or B or C)` (`Journals.cs:135`). [verified]
- Faults of callbacks registered on a cancelled token are swallowed two ways by the two `IRunHost` implementations: `ManualHost.Signal`
  catches `AggregateException` from `Cancel()` (`Testing/ManualHost.cs:55-62`), `ThreadPoolHost.Signal` calls `CancelAsync().ContinueWith(observe)`
  via `CancellationSources.CancelLettingCallbackFaultsGo` (`CancellationSources.cs:9-14`, `Loop/ThreadPoolHost.cs:23`). [verified]
- Every unfiltered catch-all is at a consumer-code, clock, console, loop or journal-close boundary; 3 (`PlainTextReporter.cs:153,266`,
  `TaskOutcome.cs:86`) are consumer-code boundaries the standard's text does not enumerate. [verified sites; classification is judgement]

### 1.4 `Try*` patterns
Pattern: `grep -rn -E "\b\S+\s+Try[A-Z]\w*\s*[<(]"`. [verified]
- `bool TryX(..., out T)`: public `Graph.TryGetNode` (`Graph.cs:108`), `Snapshot.TryGetNode` (`Snapshot.cs:264`), `Snapshot.TryGetBlocked` (`:282`),
  `NodePath.TryParse` (`NodePath.cs:70`); internal `Graph.TryGetDependency` (`:135`), `Graph.TryGetPosition` (`:153`), `Inbox.TryTake` (`Loop/Inbox.cs:60`). 7.
- Nullable-return "Try": `JournalFile.TryClaimNew` → `ClaimedFile?` (`JournalFile.cs:202`), `ConsoleStop.TryHookTerminate` → `PosixSignalRegistration?`
  (`ConsoleStop.cs:110`). 2. So `Try` names two shapes.
- Throwing twin: `NodePath.Parse`/`TryParse`; `Snapshot[path]`/`TryGetNode`. `Graph` has `TryGetNode` but no throwing lookup by path.
- Nullable "problem" functions (not named Try) return `string?`: `ClockWaitRules.ProblemWith`, `GracePeriodRules.ProblemWith`; `LimitSizes.ProblemsWith`
  yields `IEnumerable<string>`.

### 1.5 How errors reach the app [verified]
- **Before a run** (exceptions): `GraphException` from `Build`; `ArgumentException` family; `RunConfigurationException` and `Journal*Exception`
  from `Run.Start`/`Runner.Start`/`ScriptedRun.Start`; `JournalAccessException`/`JournalFormatException`… from `Journals.ListAsync`/`DeleteAsync`.
- **Listing**: per-file errors become data, `JournalListing.Unreadable` → `UnreadableJournal.Exception` typed `DaglineException` (`UnreadableJournal.cs:27`).
- **During a run** (data on the result, never thrown): `RunResult.ReporterErrors` (`IReadOnlyList<ReporterError>`, `RunResult.cs:34`);
  `RunResult.JournalError` and `RunEnded.JournalError` (`Exception?`, the raw `IOException`/`UnauthorizedAccessException`, `RunResult.cs:46`,
  `RunEvent.cs:357`); a task body's escape becomes the task's `Failed`/`Unexpected` status with message and detail.
- **To a task body**: `SaveCheckpointAsync`/`ClearCheckpointAsync` fault with `InvalidOperationException` (save refused, `CheckpointSave.RefusalOf`)
  or `JournalWriteException` (wrapping the same file-system failure plus a `Snapshot`, `RunLoop.cs:241`).
- **Loop fault**: `Run.Result` faults with the original exception (`RunLoop.cs:175`).
- So one journal write failure has two public representations: raw `Exception?` on `RunResult`/`RunEnded`, and `JournalWriteException` to a saving task.

## 2. Validation

### 2.1 Helpers in use
Pattern: `grep -rn -oE "[A-Za-z]+Exception\.ThrowIf[A-Za-z]*"` and `Arguments\.`. [verified]

| Helper | Calls | 
|---|---|
| `ArgumentNullException.ThrowIfNull` | 37 |
| `ArgumentException.ThrowIfNullOrWhiteSpace` | 4 (all journal `directory`: `Journal.cs:63,115`, `Journals.cs:51,123`) |
| `ArgumentException.ThrowIfNullOrEmpty` | 1 (`Node.cs:88`, limit name) |
| `ArgumentOutOfRangeException.ThrowIf{Negative,LessThan,LessThanOrEqual,GreaterThan,GreaterThanOrEqual}` | 14 |
| `ObjectDisposedException.ThrowIf` | 1 |
| `Arguments.ThrowIfAnyNull` (`Arguments.cs`, internal, core only) | 3 (`Node.cs:111`, `Run.cs:120`, `TaskContext.cs:496`) |
| hand-written `if (...) throw new Argument...` | 4 (`Journal.cs:150-156` `ThrowIfUndefined`, `TaskContext.cs:437-441` checkpoint size, `JournalId.cs:41` `ThrowIfNotValid`, `Graph.cs:147`) |
| other local `ThrowIf*` helpers | `ChunkedList.ThrowIfOutOfRange`, `GraphBuilder.ThrowIfBuilt`, `JournalLocation.ThrowIfNotFound`, `TaskContext.ThrowIfAnyNull` (wraps `Arguments`), Testing: `InstantClock.ThrowIfPastGuard/ThrowIfPast/ThrowIfOutOfRange×2`, `ScriptedClock.ThrowIfPastGuard`, `ScriptedRun.ThrowIfNegative`, `TaskHarness.ThrowIfPastTheGuard` |

- Same index guard twice: `Graph.cs:95-96` and `ChunkedList.cs:97-98` (`ThrowIfNegative(index)` + `ThrowIfGreaterThanOrEqual(index, Count)`). [verified]
- The timer maximum `TimeSpan.FromMilliseconds(uint.MaxValue - 1)` is defined twice: `ClockWaitRules.cs:15` (`Maximum`) and
  `Testing/InstantClock.cs:44` (`_maxTime`); Testing cannot reach the internal one. [verified]
- Enum-argument checks: `JournalDurability` validated (`Journal.cs:150`); `RunOutcome` validated in `ToExitCode`; `NodeStatus` in `IsSettled` not
  (undefined → false); `SpectreOptions.Display` not validated (undefined value falls into the `_ =>` Auto arm, `Spectre/AutoReporter.cs:40`). [verified]

### 2.2 Public members with parameters: validate vs not
Method: every entry in `PublicAPI.Shipped.txt` + `Unshipped.txt` with a parameter or `init` (excluding `*REMOVED*`, compiler-generated record
`Equals`/operators/`PrintMembers`/copy constructor, and interface declarations `IReporter`/`IRunHost`/`TaskBody`), checked against its body. [verified
except where noted]

**Dagline (core): 41 members with parameters.**
- Validate every reference-type parameter on entry: 34. `GraphBuilder.Group/Task`, `GroupNode.Group/Task` (via `ChildNodes.cs:15,25-26`);
  `GroupNode`/`TaskNode` `.Title/.Limit/.Requires×2/.After×2` (12, via `Node.SetTitle/NameLimit/Declare`, `Node.cs:77-115`; delegation counted by
  grep, 12 calls); `Journal.New/Continue`; `Journals.ListAsync/DeleteAsync` (id via `JournalLocation.Of` → `JournalId.ThrowIfNotValid`);
  `NodePath.Parse`; `PlainTextReporter` ctor and `OnEventAsync`; `RunOptions.Limits/TimeProvider/Journal/Reporters.init`; `TaskContext.AddDetail/
  AddWarning/Fail/SaveCheckpointAsync/SetMessage/StatusOf/WaitUntilAsync`, `SetCount` (ranges); `ConsoleStop.Hook`; `Run.Start`; `Runner.Start`/
  `RunAsync` (delegate to `Run.Start`).
- Only nullable or value-type parameters (nothing to null-check): `Graph.TryGetNode`, `Snapshot.TryGetNode/TryGetBlocked/[path]`,
  `Journals.IsValidId`, `NodePath.TryParse`, `TaskContext.BeginWaiting/SetStatusText`, `NodeStatusExtensions.IsSettled`, `RunOutcomeExtensions.ToExitCode`.
- Reference-type parameter **not** validated: `DaglineException(string message)` and `(string message, Exception innerException)` (BCL convention). 2.
- Value-type `init` setters `RunOptions.MaxRunningTasks/GracePeriod/ReporterWait` are **not** validated at the setter; they are checked later,
  aggregated, in `RunSettings.From` (`RunSettings.cs:24-42`) at `Run.Start`. The reference-type `init` setters of the same record validate
  immediately (`RunOptions.cs:46,68,110,131`), and the reporter list's elements are checked at `Run.Start` (`Run.cs:120`). So `RunOptions` uses
  three timings: immediate per-setter throw, deferred aggregated `RunConfigurationException`, deferred single `ArgumentException`.

**Dagline.Spectre: 6 members** (`SpectreReporter.Create`, `SpectreOptions.PlainText/Display/Ascii/Console/TimeProvider.init`). All reference
parameters are nullable (null means "default"); none validates; `Display` enum not range-checked. Internal `AutoReporter`/`Display.OnEventAsync`
null-check (`AutoReporter.cs:17-18`, `Display.cs:28-29`).

**Dagline.Testing: 9 members** (`InstantClock` ctor, `CreateTimer`, `ScriptedRun.Start/Advance/Finish/PumpUntil/PumpUntilAsync`, `TaskHarness.For`,
`RunAsync`/`RunUntilWaitingThenStopAsync` take only a token). All with checkable parameters validate (`InstantClock.cs:62,105`, `ScriptedRun.cs:97,154,173,189,307`,
`TaskHarness.cs:111`). `ScriptedRun.Start` checks `options` itself (`:97`) before `Run.Start` re-checks it.

### 2.3 Aggregated-problem validation: 2 styles [verified]
- `GraphException.Problems : IReadOnlyList<GraphProblem>` (public record with `NodePath? Path` + `Message`), built by `GraphValidation.Problems`.
- `RunConfigurationException.Problems : IReadOnlyList<string>`, built in `RunSettings.From` from `LimitSizes.ProblemsWith` (`IEnumerable<string>`),
  `GracePeriodRules.ProblemWith` and `ClockWaitRules.ProblemWith` (`string?`).
- Both messages formatted by the one `ProblemsText.Under` (`GraphException.cs:23`, `RunConfigurationException.cs:21`).
- `Journals.ListAsync` aggregates per-file failures as `UnreadableJournal` objects: a third aggregate shape, data rather than an exception.

## 3. Mapping between representations [verified unless noted]

| Pair | Converter(s) | One converter? |
|---|---|---|
| task state → `NodeSnapshot` | `TaskInstance.ToNodeSnapshot` (`TaskInstance.cs:80`) | yes |
| group roll-up → `NodeSnapshot` | `RollUp.SnapshotOf(BuiltGroup)` (`RollUp.cs:123`) | yes |
| progress samples over a published snapshot | `NodeSnapshot.WithProgress` (`NodeSnapshot.cs:285`), `CurrentSnapshot.LayProgressOver` (`Loop/CurrentSnapshot.cs:80`), `Snapshot.WithNodes` (`Snapshot.cs:290`) | layered: one per level |
| change set → `Snapshot` | `SnapshotTaker.Take` (`SnapshotTaker.cs:110`, the one `new Snapshot(` at `:130`) via `StepCore.SnapshotAfter/TakeSnapshot` | yes |
| status counts | `TaskCounts.OfOneTask` and `TaskCounts` ctor (`TaskCounts.cs:131`), `StatusCounts` (`RollUp.cs:78,83`) | yes |
| limits → `LimitUse` | `Slots.cs:60` | yes |
| `NodeSnapshot` → `TaskSettledEntry` | `TaskSettledEntry.Of` (`JournalEntry.cs:97`) | yes |
| other domain → entries | inline `new XEntry(...)` in `StepCore.cs:314,325,619,721,773,774`; `HeaderEntry` in `JournalFile.cs:77` | 7 inline constructions, no converter type |
| `NodePath` → entry `string` path | `.ToString()` at `StepCore.cs:325,619,773,774`, `JournalEntry.cs:99,108`; back: `JournalFold.cs:99,111`, `Continuation.cs:50` | repeated at ~9 sites; entries store paths as `string` |
| JSON line ↔ entry | `JournalFile.ReadEntry` (`JournalFile.cs:369`) + source-gen `JournalJson` (`JournalJson.cs:20`) | yes |
| entries → fold | `JournalFold.Of` (`JournalFold.cs:84`) | yes |
| fold → public listing types | `JournalFold.NextRun` → `JournalInfo` (`:50`), `JournalFold.LatestRun` → `JournalRunSummary` (`:59`), `new JournalSummary(fold, inUse)` (`Journals.cs:62`) | yes |
| fold → resumed task | `TaskInstance.EarlierSuccess(task, TaskSettledEntry)` (`TaskInstance.cs:61`), checkpoint via `JournalFold.CheckpointAt` (`StepCore.cs:139`), keep rule `Continuation` | yes |
| `RunOutcome` → `JournalEnding` | `JournalSummary.cs:78-85` switch | yes, but a second switch over `RunOutcome` beside `ToExitCode` and `RunEndedEntry.IsOneARunRecords` (`JournalEntry.cs:121`) |
| exception → task outcome | `TaskOutcome.UnexpectedFailure` (`TaskOutcome.cs:52`), sole caller `RunLoop.cs:324` | yes |
| input → outcome | `Input.BodyEnded(task, TaskOutcome)` (`Loop/Input.cs:108`); `TaskInstance` settles (`TaskInstance.cs:145`) | yes |
| core `NodeSnapshot` → `Dagline.Testing.TaskOutcome` | `new TaskOutcome(task, waited, waitingText, checkpoint)` (`Testing/TaskHarness.cs:250`; internal ctor `Testing/TaskOutcome.cs:15`) | yes; but `TaskHarness.cs:244-248` restates ADR 0006 (success discards checkpoint), with a comment saying so |
| Exception → `ReporterError` | `HostedDelivery.cs:175,223` | one type, two sites (throw vs dropped-on-wait) |

- Two types named `TaskOutcome`: internal `Dagline.TaskOutcome` (`TaskOutcome.cs:7`, a body's end) and public `Dagline.Testing.TaskOutcome`
  (`Testing/TaskOutcome.cs:13`, a harness result). Different concepts, same name.
- 20 conversion functions/sites counted above; every pair has one converter except entry construction (inline at 7 sites) and the path
  `NodePath`↔`string` conversion (repeated `.ToString()`).

## 4. Configuration access [verified]

| Default | Defined at | Once? |
|---|---|---|
| max running tasks 16 | `RunOptions.cs:23` | yes |
| grace period 30 s | `RunOptions.cs:98` | yes |
| reporter wait 30 s | `RunOptions.cs:169` | yes (separate literal from the grace period) |
| both waits unlimited in the harness | `Testing/TaskHarness.cs:221,226` | override |
| 100 kept (detail / samples) | `Loop/TaskSample.cs:25` `Kept` | yes |
| checkpoint 4 KB | `TaskContext.cs:58` `_checkpointBytes` (4096 in `JournalFile.cs:120` is a buffer size, unrelated) | yes |
| 4 redraws/s | `Spectre/Display.cs:14` 250 ms | yes |
| idle line 1 min | `PlainTextReporter.cs:104` | yes |
| instant clock guard 7 days | `Testing/InstantClock.cs:42` | yes |
| durability `FlushedToDisk` | parameter defaults `Journal.cs:61` **and** `:113` | **twice** |
| timer maximum ~49.7 days | `ClockWaitRules.cs:15` **and** `Testing/InstantClock.cs:44` | **twice** |
| warnings kept 3 (display) | `Spectre/HeardEvents.cs:13` | yes |
| default clock | `RunOptions.cs:72` (`TimeProvider.System`, non-null); `PlainTextReporter.cs:130` and `Spectre/AutoReporter.cs:12` (`?? TimeProvider.System`); `ScriptedRun.cs:98` detects "default" by `== TimeProvider.System` | 3 definitions, two styles (non-null default vs null-means-default) |
| default console / writer | `Spectre/AutoReporter.cs:11` (`?? AnsiConsole.Create`), `:30` (`?? Console.Out`) | yes |
| `DisplayMode.Auto` | `SpectreOptions` default; rule at `Spectre/AutoReporter.cs:40` | yes |

- Options records: 2 (`RunOptions`, `SpectreOptions`). `RunOptions` reference members are non-nullable with defaults and validated; every
  `SpectreOptions` reference member is nullable with the default resolved in `AutoReporter`.
- Environment variable reads (`GetEnvironmentVariable`): 0. Ambient reads: `Environment.UserName`/`MachineName` (`Loop/StepCore.cs:71-72`, written
  into the run-started entry, not injected), `Environment.NewLine` (`ProblemsText.cs:10`), `Console.IsOutputRedirected` and `Console.Out`
  (`Spectre/AutoReporter.cs:30,40`), `Console.CancelKeyPress` (`ConsoleStop.cs:82,105`, the one sanctioned core exception, `#pragma` RS0030).

## 5. Logging and diagnostics [verified]
`grep -E "ILogger|Debug\.|Trace\.|EventSource|ActivitySource|Meter\b|Console\.Write"`: 1 hit, `Debug.Assert` at `Spectre/Display.cs:135`.
No logging abstraction. `src/Dagline/BannedSymbols.Console.txt` bans `T:System.Console` in core (wired in `Dagline.csproj:10`); `src/BannedSymbols.txt`
bans clock APIs for all packages. Diagnostics reach the app only as data (section 1.5) and through reporters.

## 6. DI / data access / transactions / authorization / caching [verified]
- DI (`IServiceCollection|IServiceProvider|Microsoft.Extensions`): 0 hits; only package reference in src is `Spectre.Console`. Consistent with ADR 0013.
- Data access (`DbContext|SqlConnection|Dapper|EntityFramework`): 0. Persistence is the journal file only.
- Transactions (`TransactionScope|BeginTransaction`): 0.
- Authorization (`Authoriz|Claims|Principal|Permission`): 0 (1 hit is `UnauthorizedAccessException` in `FileSystemFailure.cs:10`).
- Caching (`MemoryCache|ConcurrentDictionary|Lazy<|cache`, case-insensitive): 0.

## 7. Naming and folder organisation [verified]

- Folders: `src/Dagline` flat plus `Loop/` (15 files); every file in `Loop/` is `namespace Dagline;` (113 files under namespace `Dagline`).
  `Dagline.Spectre` flat (25), `Dagline.Testing` flat (9).
- File per type: 135 of 147 files hold one top-level type named as the file. 11 hold several: `BuiltNode.cs` (4), `JournalEntry.cs` (9 entry
  records), `RunEvent.cs` (10 events), `Loop/Effect.cs` (2), `Loop/HostedDelivery.cs` (2), `Loop/Input.cs` (3), `Loop/TaskSample.cs` (3),
  `SnapshotChange.cs` (3), `SnapshotTaker.cs` (2), `Spectre/StatusMark.cs` (2), `Spectre/StyledLine.cs` (2). (Script: count of top-level
  `class|record|struct|enum|interface|delegate` declarations per file.)

Suffixes:
| Suffix | Members | One meaning? |
|---|---|---|
| `Rules` (4, internal static) | `ClockWaitRules` (`ProblemWith` message text, `IsUnlimited`, `Maximum`), `GracePeriodRules` (`ProblemWith`, `IsUnlimited`, `DeadlineFrom`, all delegating to `ClockWaitRules` except the last), `DependencyKindRules` (`Strongest`, `MergedBy`, `Verb` = wording), `NodeStatusRules` (`Meets`, `CanMoveTo`) | no: domain rules, validation-message text and wording mixed |
| `Extensions` (2, public) | `NodeStatusExtensions.IsSettled`, `RunOutcomeExtensions.ToExitCode` | yes, but it marks "public", not a different kind: `NodeStatus` rules live in both `NodeStatusExtensions` (public) and `NodeStatusRules` (internal) |
| `Text` (5) | core internal `CountsText`, `DurationText`, `NameText`, `ProblemsText` (each 1-4 formatting functions, mostly `Of`); Spectre `DisplayText` (11 members, grab-bag) | mostly "formatting", but text helpers without the suffix exist too (`LineBreaks`, `PlainTextLines`); `DisplayText.OneLine` (`DisplayText.cs`) and `LineBreaks.OneLine` (`LineBreaks.cs:10`) have the identical body `text.ReplaceLineEndings(" ")` |
| `State` (2, public records) | `StopState`, `DrainState` | yes |
| `Kind` (4 + 1 private) | public enums `DependencyKind`, `FailureKind`; internal discriminators `EffectKind`, `InputKind`; private record `ProblemsPane.Kind` (singular/plural words) | no: the private record is not a kind enum |
| `Exception` (10) | see 1.2 | yes |
| `Entry` (9) | journal line records | yes |
| `Summary` (3) | `JournalSummary`, `JournalRunSummary` (data); Spectre `Summary` (renderer) | no |

Duration formatting is written twice (`DurationText.Of`, `Spectre/DisplayText.Duration`) with different output formats; CODING_STANDARDS
("duration formats stay with each reporter") sanctions that.

## Not covered
- Tests, samples, benchmarks, docs (out of scope).
- Whether each `InvalidOperationException` site is reachable from a consumer (only the public-member ones were noted).
- `GroupNode`/`TaskNode` delegation to `Node` validation was counted by grep (12 calls), not read member by member [inferred for each].
- Spectre's snapshot-to-frame rendering was not inventoried as "mapping".
