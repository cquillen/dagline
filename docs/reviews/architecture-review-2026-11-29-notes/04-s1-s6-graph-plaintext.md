# 04 — S1 Graph model and building; S6 Plain-text reporter and shared text

Snapshot: a checkout of `main` at e400198. Read-only scan; observations only.

## How I searched

- Read in full (cat -n) every file in both slices: S1 = Graph, GraphBuilder, GraphException, GraphProblem, GraphValidation, GroupNode,
  TaskNode, Node, NodePath, BuiltNode, ChildNodes, DeclaredDependency, Dependency, DependencyKind, DependencyKindRules,
  DependencyCycles, TaskDependencies, LimitName, NameText, TaskBody, Arguments, DaglineException (22 files);
  S6 = PlainTextReporter, PlainTextLines, CountsText, DurationText, ProblemsText, LineBreaks (6 files).
- Also read in full: `src/Dagline.Spectre/{Summary,Tally,DisplayText}.cs`, `src/Dagline/NodeStatusRules.cs`, `src/Dagline/Loop/UnmetDependencies.cs`;
  partially: `Continuation.cs` 110-140, `TaskInstance.cs` 1-40, `RollUp.cs` 1-40, member list of `NodeSnapshot.cs`.
- Usage counts: `grep -rnE "<symbol>" src --include=*.cs | grep -v "///"` per symbol (DurationText., CountsText., ProblemsText., LineBreaks., NameText.,
  Arguments.ThrowIfAnyNull, DependencyKind.(Requires|After), .Verb(), MergedBy(, Strongest(, IsSegment(, SegmentRule, .Segments, NodePath.Parse/TryParse,
  .ValidPath, LimitName, TextComparer, ByPosition, IsUpstream, TryGetDependency/DependencyPositionOf, GroupAt/TaskAt, .Depth, TaskCount, .HeldLimits,
  .Groups, NodesBeneath(, WithAncestors(, Ancestors(, TryGetNode(, Positions). Also `ReplaceLineEndings`, `{ Count: { }` patterns, `== 1 ?` plural patterns,
  duration interpolations (`TotalSeconds|TotalMinutes|...`, `{...Grace|Period|Delay|Duration...}`) over src/.
- History-comment grep over all 28 slice files: `\b(now|instead of|instead|used to|old engine|no longer|previously|was)\b`, then manual filter.
- `git log --oneline` on PlainTextLines/CountsText/DurationText and NodePath/Node/GraphValidation.

## A. Structure

### S1 types (lines; role; used by)  [verified]

| Type | Lines | Role | Used by (src/) |
|---|---|---|---|
| `Graph` (public) | 159 | Immutable built graph; public `IReadOnlyList<Node>` of handles + internal compiled model (`Nodes`, `Tasks`, `Positions`, `LimitNames`, `TaskAt`, `GroupAt`, `TryGetDependency`, `DependencyPositionOf`) | StepCore, RollUp, Continuation, UnmetDependencies, Slots, LoopTaskRun, Snapshot |
| `GraphBuilder` (public) | 127 | Root scope; `Build` validates then constructs `Graph`; owns `_isBuilt` single-use flag and the declared-dependency list | samples/tests, `Dagline.Testing/TaskHarness.cs:212` |
| `GraphException` | 35 | Carries `GraphProblem` list; message via `ProblemsText.Under` | GraphBuilder |
| `GraphProblem` | 26 | (Path?, Message) record | GraphValidation |
| `GraphValidation` (internal static) | 98 | All build-time problems: invalid segment, duplicate path, case-only siblings, per-dependency problems (other builder, self, ancestor, descendant), cycles | GraphBuilder |
| `Node` (public abstract) | 119 | Handle base: Path, ValidPath, Segment, Parent, TitleText, Limits, Builder; Ancestors/WithAncestors; protected SetTitle/NameLimit/Declare | everywhere in S1 |
| `TaskNode` / `GroupNode` (public) | 144 / 184 | Fluent handles; GroupNode also a scope (Children) | consumers |
| `ChildNodes` (internal) | 40 | One scope's children; AddGroup/AddTask; InDeclarationOrder | GraphBuilder, GroupNode, GraphValidation |
| `NodePath` (public record struct) | 87 | Path value; Parse/TryParse; internal AtRoot/Child (unvalidated); IsSegment; SegmentRule text | everywhere |
| `BuiltNode`/`BuiltTask`/`BuiltGroup`/`Upstream` (internal records) | 85 | Compiled node per position | StepCore, RollUp, Continuation, UnmetDependencies, Slots, HeldTasks, TaskInstance, NodeSnapshot ... (22 files reference) |
| `DeclaredDependency` | 4 | (Dependent handle, Upstream handle, Kind) | GraphBuilder, GraphValidation, DependencyCycles, TaskDependencies, DependencyKindRules |
| `Dependency` (public) | 19 | Snapshot-facing (Upstream path, Kind) | BuiltNode, NodeSnapshot |
| `DependencyKind` (public enum) | 13 | Requires / After | |
| `DependencyKindRules` (internal static) | 34 | Strongest, MergedBy, Verb | GraphValidation, TaskDependencies |
| `DependencyCycles` | 106 | Iterative DFS cycle finder over handles | GraphValidation |
| `TaskDependencies` | 56 | Resolves per-task upstreams (own + inherited, merged, requires wins) and per-node declared list | Graph ctor only |
| `LimitName` (internal record struct) | 24 | Ordinal-compared limit name | Node, Graph, LimitSizes, Slots, StepCore |
| `NameText` (internal static) | 10 | `enum.ToString().ToLowerInvariant()` | CountsText, PlainTextLines (6), TaskInstance |
| `TaskBody` (public delegate) | 29 | Task work signature | |
| `Arguments` (internal static) | 19 | ThrowIfAnyNull | Node, Run, TaskContext (3 callers) |
| `DaglineException` (public) | 31 | Exception base | |

### S6 types  [verified]

| Type | Lines | Role | Used by |
|---|---|---|---|
| `PlainTextReporter` (public) | 284 (≈100 are XML remarks) | IReporter; blocked-streak coalescing; idle "tasks:" line on a TimeProvider timer; one Write+Flush per event | Spectre `AutoReporter.cs:33`, `Display.cs:128` |
| `PlainTextLines` (internal static) | 281 | Every plain-text line and the summary | PlainTextReporter only |
| `CountsText` | 40 | Plural counts; PerStatus list in lifecycle order with "(N earlier)" | PlainTextLines only (13 calls) |
| `DurationText` | 32 | `3.1s` / `1m15s` / `2h14m`, clamp negatives, round down | PlainTextLines only (5 calls) |
| `ProblemsText` | 11 | Heading + "- problem" lines | GraphException, RunConfigurationException |
| `LineBreaks` | 20 | OneLine / OneLineOrNone / Lines | Journal, JournalFold, LoopTaskRun, PlainTextLines, TaskContext, TaskInstance (4); copied in Spectre |

### Direction  [verified]
- S1 depends on nothing volatile: no I/O, clock, threads. `GraphException` → `ProblemsText` (S6) is the only S1→S6 edge.
- `PlainTextReporter` is the one volatile type here (TextWriter, ITimer via TimeProvider, a `Lock`). It depends on policy types (RunEvent, Snapshot,
  `GracePeriodRules.IsUnlimited` at `PlainTextLines.cs:135`), not the reverse. Core holds no Console reference here.
- `BuiltNode` carries display-ready data alongside engine data: `Dependencies` as public `Dependency` records and `Limits` as `IReadOnlyList<string>`
  "as a snapshot shows them" (`BuiltNode.cs:15-16,21-22`) next to `Upstreams`/`HeldLimits` as positions. The compiled model serves both the engine and the snapshot.

### Cycles  [verified]
- `GraphBuilder` ↔ `Node` (`Node.Builder`, builder reaches nodes via `ChildNodes`) ↔ `ChildNodes` ↔ `GroupNode` (owns a `ChildNodes`). Inherent to handle-scoped building.
- `Graph` doubles as the public handle list and the internal compiled model; Loop types reach `Graph.Nodes/Tasks/Positions` directly. No cycle between slices found.

### Type leakage  [verified]
- `Node.Path` is public and, before Build, can hold an invalid `NodePath`: `NodePath.AtRoot`/`Child` (`NodePath.cs:81-83`) construct without validation,
  so the public `NodePath` type's documented invariant (`NodePath.cs:10-13`) does not hold for handles with a bad segment. A second property `Node.ValidPath`
  (`Node.cs:50`, nullable) exists to tell the two apart; used 4× in GraphValidation, 1× in Node.
- `NodePath.Segments` is `IReadOnlyList<string>` and re-splits the text on every call (`NodePath.cs:37`); the one src caller is Spectre `GroupsPane.cs:67` (`Segments[^1]`).

### Wiring  [verified]
- Graph compilation happens inside the `Graph` constructor (`Graph.cs:26-68`, 43 lines with a local function building `BuiltTask`/`BuiltGroup` with 9 and 7 positional args).
  `TaskDependencies` is constructed only there. No separate compiler type.
- `GraphBuilder.Build` is the composition point: `GraphValidation.Problems` then `new Graph(...)`.

### Shallow / pass-through  [verified]
- `TaskNode` and `GroupNode` each have 6 public methods (Title, Limit, Requires×2, After×2) whose bodies are identical one-line forwards to `Node`'s
  protected SetTitle/NameLimit/Declare, differing only in return type (fluent chaining). 12 forwarders; XML docs differ (task vs group wording).
- `GraphBuilder.Group/Task` and `GroupNode.Group/Task` forward to `ChildNodes.AddGroup/AddTask` (4 forwarders).
- `Graph.DependencyPositionOf` wraps `TryGetDependency` with a throw (1 caller, `Loop/LoopTaskRun.cs`).
- One-member static types: `NameText`, `ProblemsText`, `Arguments`; 4-line `DeclaredDependency`.

### Grab-bags  [verified]
- `DependencyKindRules` says it is "the one home of each question asked of a dependency kind" (`DependencyKindRules.cs:5`) but holds: `Strongest` (kind rule),
  `MergedBy` (an operation on `DeclaredDependency` lists), `Verb` (wording for GraphValidation messages). The kind's key question, "does a status meet it",
  lives in `NodeStatusRules.Meets` (`NodeStatusRules.cs:9-14`), not here.
- `LineBreaks` mixes text-keeping policy (OneLineOrNone for messages, Lines for detail — used by TaskContext/TaskInstance/Journal) with printing (OneLine for PlainTextLines).

### Size  [verified]
- Over 200 lines: `PlainTextReporter` 284 (code ≈180), `PlainTextLines` 281. `GroupNode` 184 (mostly docs).
- Methods > 40 lines: `Graph..ctor` 43 (`Graph.cs:26-68`). `PlainTextLines.About` 32 (`24-55`), `DependencyCycles.ExploreFrom` 34 (`56-89`).
- > 4 params: `BuiltTask` 9, `BuiltGroup` 7 positional record params. No behaviour-selecting bool params in either slice (Spectre `Tally.Join(..., bool word)` `Tally.cs:22` is outside).

## B. Accretion residue

### Segment type (extra question)  [verified]
- No segment type. Segments are raw `string` past the public boundary: `Node.Segment` (`Node.cs:44`), `ChildNodes.AddGroup/AddTask(string)`,
  `NodePath.Child(string)`, `NodePath.Segments : IReadOnlyList<string>`. The rule is one function, `NodePath.IsSegment` (`NodePath.cs:85-86`), called at 5 sites:
  `Node.cs:27`, `GraphValidation.cs:24,40,57`, `NodePath.cs:72`. Rule text `NodePath.SegmentRule` is used in NodePath.Parse and GraphValidation.InvalidSegment.
  Validation is deferred to Build by design (ADR 0001, GraphBuilder remarks 18-19); CODING_STANDARDS line 27 names "a segment" as a small type once validated.

### Representations of a node (extra question)  [verified unless marked]
1. Handles: `Node` / `TaskNode` / `GroupNode` (public, mutable until built).
2. Compiled: `BuiltNode` / `BuiltTask` / `BuiltGroup` (internal, by position).
3. Public read model: `NodeSnapshot` (one class for both kinds, `IsGroup` bool, `NodeSnapshot.cs:54`; 291 lines).
4. Per-task run state: `TaskInstance` (`TaskInstance.cs:26`, 398 lines, wraps a `BuiltTask`).
5. Per-group run state: arrays indexed by position in `RollUp` (`_groupCounts`, `_warningsBeneath`, `_warningsOf`, `_isChanged`; `RollUp.cs:35-40`) and in
   `UnmetDependencies` (`_unmet`, `_settledTold`, `_cannotSucceed`; `UnmetDependencies.cs:25-29`).
6. `Dagline.Testing/TaskOutcome.cs` copies NodeSnapshot fields (e.g. `StatusText`, line 22/61) [inferred: not read in full].
- `Graph` maps handle→position by path lookup then `ReferenceEquals` (`Graph.cs:153-154`); `Graph.Positions` keyed by `NodePath`.

### Representations of a dependency  [verified]
- Three: `DeclaredDependency` (handle, handle, kind), `Dependency` (public; upstream path, kind — per node as declared, merged), `Upstream` (position, kind — per task,
  own + inherited, merged). Limits likewise three: `LimitName` on Node, `IReadOnlyList<string>` on BuiltNode, `ImmutableArray<int> HeldLimits` positions.

### Is the dependency rule decided in one place? (extra question)  [verified]
- Requires-wins merge: one home, `DependencyKindRules.Strongest` via `MergedBy`, used by `GraphValidation.Merged` (`72-75`) and `TaskDependencies.Merge` (`54-55`).
- Kind→met: one home, `NodeStatusRules.Meets` (`NodeStatusRules.cs:9-14`), used by `UnmetDependencies.Settled` (`:69`).
- Pattern matches on `DependencyKind` outside the two rule homes: `UnmetDependencies.cs:92` (`kind is DependencyKind.Requires` — "can a failure make it unmeetable"),
  `Continuation.cs:132` (`upstream.Kind is DependencyKind.After`). Total kind switches/matches in src: 5 sites (Meets, Strongest, Verb, UnmetDependencies:92, Continuation:132).
- "A group means whatever is beneath it" is expressed separately at 6 sites, each answering a different question:
  - inheritance downward of group-declared deps: `TaskDependencies.ResolveUpstreams` (`41-51`, `WithAncestors`);
  - group as upstream, settles/succeeds from its tasks: `RollUp` (group status precedence `RollUp.cs:23-31`) feeding `UnmetDependencies.Settled` told by the group;
  - failure reaching groups above: `UnmetDependencies.Reach` (`104-111`);
  - cycle semantics: `DependencyCycles.InLineWith` (`95-96`, ancestors + beneath);
  - which statuses a task may read: `Graph.TryGetDependency` (`136-137`, handle's `WithAncestors` against task upstreams);
  - earlier-success keeping: `Continuation.PrerequisitesOf` (`129-134`, group → its tasks).
  [inferred] these are distinct questions, not copies of one decision, but no single type states the group rule.
- ADR 0013 (handle from another builder) checked once at build (`GraphValidation.cs:82`) and once at read time (`Graph.TryGetPosition` ReferenceEquals, `Graph.cs:154`).
- ADR 0001 errors all surface in `GraphValidation.Problems` (`12-30`); "dependency on a path that does not exist" is impossible with handles and appears as "another builder".

### Dead / unused  [verified for src/]
- Public `Graph.this[int]`, `Graph.TryGetNode`, `Graph.GetEnumerator`: 0 callers in src/; `TryGetNode` used in `tests/Dagline.Tests/GraphTests.cs:69-85`.
  [inferred] they exist as public API for consumers; samples not searched for indexer/enumeration.
- `NodePath.Parse/TryParse`: 1 src caller (`Dagline.Testing/TaskHarness.cs`).
- No unused internal member found in the slices (every internal listed above has ≥1 caller).

### History-narrating comments  [verified]
- None in the 28 slice files (matches were all present-tense descriptions: "was added", "was named", "can no longer be written" describes a state).
- Outside the slice: `Dagline.Spectre/DisplayText.cs:32-34` cites "#98 decided after measuring" (history of a decision).

### S6 duplication with Spectre (extra question)  [verified]
Selection of summary content is shared: both reporters read the same Snapshot answers (`Failed`, `Cancelled`, `TryGetBlocked`, `WithWarnings`,
`WithWarningsInThisRun`, `EarlierSuccessesWithWarnings`, `WarningCount`, `Counts.Unsucceeded`, `SetAside`, `JournalPathsNotInGraph[Unsucceeded]`).
Formatting and some decisions are implemented twice:
- Duration: `DurationText.Of` (`3.1s`, `1m15s`, `2h14m`) vs `DisplayText.Duration` (`45s`, `20m 44s`, `1h 15m`). Both clamp negatives to zero and round down
  (`DurationText.cs:17-20`, `DisplayText.cs:47-50`) — the same rule written twice with different output formats.
- Plural count: `CountsText.Of` (no grouping) vs `DisplayText.Count` (N0 grouping). "(N earlier)" after succeeded: `CountsText.Earlier:38-39` vs `Tally.cs:35-38`.
- Per-status count list: `CountsText.PerStatus` (lifecycle order from `Enum.GetValues`, "no tasks") vs `Tally.Parts/Long` (hand-ordered list starting with succeeded,
  splits working/waiting, appends warnings, "no tasks").
- Progress composition "status text on one line, then `, ` count; count = `c of t` or `c`": `PlainTextLines.Progress` (`219-236`) vs `Spectre Summary.Progress`
  (`214-224`) + `DisplayText.Progress` (`66-71`). Same pattern `{ Count: { } , Total: { } }` at `PlainTextLines.cs:223` and `DisplayText.cs:68`.
- Line breaks to space: `LineBreaks.OneLine` vs `DisplayText.OneLine` — an acknowledged copy across the package boundary (`DisplayText.cs:31-35`).
- Kept lines + "and N more": `PlainTextLines.Kept` (`269-280`) vs `Summary.Kept` (`227-239`).
- Journal-not-recorded branch `Outcome is RunOutcome.Unrecorded ? missing : end-not-recorded`: `PlainTextLines.NotRecorded` (`116-119`) vs `Summary.NotRecorded` (`58-60`).
- Failure-kind match `task.Failure is FailureKind.Unexpected`: `PlainTextLines.cs:142` vs `Summary.cs:181`.
- Divergence in content: Spectre prints "N tasks were not reached" (`Summary.cs:70-76`, `Snapshot.NeverReached`); plain text does not (counts them as pending/ready,
  `PlainTextReporter.cs:46-47`). Spectre has no "run started" journal counts line (it has a header instead).
- Inside core the #45 rule holds: `DurationText`/`CountsText` are the only duration/count formatters in `src/Dagline` (no other duration interpolation found).
  But `PlainTextLines` writes 5 counts with inline `Invariant($"...{n}...")` instead of CountsText: lines 89, 163, 170, 253, 264 (unpluralised forms such as `set aside: 1`).
- Smallest-surface rule ("wording, number and duration formats, and ordering stay with each reporter") means the differing formats are intended;
  the shared rules (clamp/round-down, progress composition, which not-recorded message) are what repeat.

### Other
- `RunEvent` type switch: `PlainTextLines.About` (`24-55`) is the plain-text switch over event types; [inferred] Spectre has its own (HeardEvents/Display), not read.
- `StopRequester` switch with `ArgumentOutOfRangeException` default (`PlainTextLines.cs:128-133`); `DependencyKindRules.Verb` uses `UnreachableException`; `NodeStatusRules.Meets`
  uses `ArgumentOutOfRangeException` — two styles of default arm.

## C. State and side effects

- S1 logic runs with no file system, clock, network or threads [verified]. `GraphBuilder` and handles are documented single-threaded (`GraphBuilder.cs:26`); no locks.
- Mutable state in S1: `GraphBuilder._isBuilt`, `_dependencies`; `Node._limits`, `TitleText`; `ChildNodes._nodes`. All guarded by `ThrowIfBuilt` after argument checks
  (called at 5 sites: ChildNodes ×2, Node.SetTitle, NameLimit, Declare ×2) [verified].
- Temporal coupling S1: handles mutate until Build; Build that throws leaves the builder usable (documented `GraphBuilder.cs:91-92`). `Node.Path` is only trustworthy after a successful Build.
- `PlainTextReporter` shared mutable state touched from two threads (event caller and timer callback): `_blocked`, `_source`, `_idleTimer`, `_idleTimerArmed`, `_lastLine`,
  `_idleLineFailure` — all read/written under `_gate` (`Lock`) in `OnEventAsync` (`:147`) and `PrintIdleLine` (`:244`) [verified]. Timer from injected `TimeProvider`, so testable.
- Temporal coupling S6: the idle timer exists only after `RunStarted` (`StartOver`, `:196-206`); events before it print but arm no timer (`Print` checks `_idleTimer is not null`).
  A timer-callback exception is parked in `_idleLineFailure` and rethrown on the next event (`:172`, `:266-272`).
- Statics: only immutable (`_idleAfter`, `_lifecycleOrder`, `SearchValues`, `ByPosition` comparer). No AsyncLocal/ThreadStatic.
- Cross-cutting: argument validation is per-site `ThrowIfNull` + `ThrowIfBuilt`; collection-null check shared via `Arguments.ThrowIfAnyNull` (3 callers).

## Not covered
- Spectre's event handling (HeardEvents, Display, panes) beyond Summary/Tally/DisplayText; `NodeSnapshot`, `Snapshot`, `TaskInstance`, `RollUp`, `StepCore` beyond the lines cited.
- Tests for these slices were not counted. Samples were not searched for use of `Graph` indexer/enumeration.
- ADR texts were not re-read; I relied on the quotes in the task.
