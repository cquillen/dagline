# S4: Snapshot, status, roll-up, events and the reporter contract

Snapshot root: a checkout of `main` (e400198). All paths relative to it. Line numbers are per file.

## How I searched

- Read in full: `src/Dagline/{Snapshot,SnapshotChange,SnapshotTaker,NodeSnapshot,NodeStatus,NodeStatusExtensions,NodeStatusRules,StatusCounts,TaskCounts,RollUp,RunEvent,IReporter,ISnapshotSource,ReporterError}.cs`, `src/Dagline/Loop/{CurrentSnapshot,HostedDelivery}.cs`, `ChunkedList.cs` (head), `CountsText.cs`, `NameText.cs`.
- Followed out into: `Loop/StepCore.cs` (lines 117-170, 275-295, 330-360, 378-440, 480-555, 640-720, 868-880, 950-995), `TaskInstance.cs` (40-130, 330-395), `Loop/LoopTaskRun.cs` 85-100, `JournalFold.cs` 60-140, `PlainTextLines.cs` 20-100, `PlainTextReporter.cs` 160-220, `Spectre/GroupsPane.cs` 55-85, `Graph.cs` 40-75, `Run.cs` (grep).
- Status inventory: `grep -rnE "NodeStatus\.|IsSettled\(\)" src --include=*.cs` minus `///` lines, plus `grep -rnE "[Ss]tatus switch|Status ==|\{ *Status:|To:|From:|is NodeStatus|Enum.GetValues<NodeStatus>|\(NodeStatus\)" src` to catch property patterns and casts. 93 code lines over 26 files (per-file counts at the end of section B).
- Event-type switches: `grep -rnE "(is|case) (RunStarted|TaskStatusChanged|...|RunEnded)\b"` plus switch-arm lines, over `src`.
- Member askers: the PublicAPI files give 27 `Snapshot` + 26 `NodeSnapshot` = **53** public members (confirmed). For each name I ran `grep -rnE "\.<Member>\b"` over `src/Dagline.Spectre`, `src/Dagline/PlainTextLines.cs`, `src/Dagline/PlainTextReporter.cs`, `src/Dagline.Testing`, `samples` and read each hit by hand to tell `Snapshot.X`, `NodeSnapshot.X`, `TaskCounts.X` and unrelated names (glyphs, palette, enum values) apart. Property patterns (`{ Count: ..., Total: ... }`) were grepped separately. For members with no asker I then grepped `tests/` and `docs/`.

## A. Structure

### Types (size; role; used by)

| Type | Lines | Role | Used by |
|---|---|---|---|
| `Snapshot` (public sealed class) | 296 (mostly XML docs) | Immutable view of a run at one instant; 13 lazily cached derived lists/lookups | reporters, `Run.Current`, `RunResult`, `StepCore`, `CurrentSnapshot` |
| `SnapshotChange`, `RunMilestones`, `NodeChange` (internal records) | 29 | What one event changed: number of queued node changes, milestones, run counts, slot tally | `StepCore`, `SnapshotTaker`, `Effect` |
| `SnapshotTaker` + `SnapshotJournal` (internal) | 259 | The only snapshot builder: queues node changes, applies them to a `ChunkedList<NodeSnapshot>`, lays progress samples, builds slot views | `StepCore` only |
| `NodeSnapshot` (public sealed class) | 291 | Immutable view of one node; 26 public members, `internal init` setters | everyone |
| `NodeStatus` (public enum) | 33 | the 7 statuses | everywhere |
| `NodeStatusExtensions` (public static) | 21 | `IsSettled` only | 5 callers |
| `NodeStatusRules` (internal static) | 27 | `Meets(kind)`, `CanMoveTo(to)` | `UnmetDependencies:69`, `TaskInstance:370` |
| `StatusCounts` (internal sealed, mutable) | 49 | Mutable tally (`Move`, `Count(WaitingChanged)`) with cached `TaskCounts` copy | `RollUp` only |
| `TaskCounts` (public sealed, immutable) | 133 | Public counts view; owns the tally layout (`EarlierSuccessesAt`, `WaitingAt`, `TallyLength`); flyweights for one task | `Snapshot`, `NodeSnapshot`, `GroupSettled`, `JournalSummary`, `StatusCounts`, `JournalFold`, `TaskInstance` |
| `RollUp` (internal sealed) | 232 | Run counts + each group's counts, status, warnings; records changed groups for the taker; collects settled groups | `StepCore` only |
| `RunEvent` + 9 sealed records | 362 (mostly docs) | closed event hierarchy | reporters, `StepCore`, `RollUp`, `Effect`, `HostedDelivery` |
| `IReporter` | 61 | one method, `OnEventAsync(event, snapshot, token)` | 4 implementations in `src/` (PlainTextReporter, Spectre `AutoReporter`, `Display`, Testing `TaskHarness.WaitWatcher`); 20 in `src`+`tests`+`samples` |
| `ISnapshotSource` | 18 | `Current` | implemented by `CurrentSnapshot` and by `Run` (`Run.cs:24`, `Current => _loop.Source.Current`, l.44), plus 2 test fakes (`SlotTryTests:93`, `StepCoreEffectTests:426`) |
| `ReporterError` (public sealed record) | 31 | dropped reporter, event, exception | `HostedDelivery`, `RunResult` |
| `CurrentSnapshot` (internal) | 106 | volatile published snapshot + read-time progress overlay | `RunLoop`, `LoopTaskRun`, `StepCore` (as `ISnapshotSource`), `Run` |
| `HostedDelivery` + `HostedReporter` (internal) | 268 (2 types) | per-reporter queue, one call at a time through `IRunHost`, drop on throw / at reporter wait end | `RunLoop` |

### Direction / leakage
- [verified] Nothing in the slice touches the file system, console, Spectre or real clock. Time arrives as `DateTimeOffset` values; threads only via `IRunHost.DeliverToReporter` / `host.Signal` (`HostedDelivery.cs:143, 256`).
- [verified] `RollUp` (policy) takes the public `RunEvent` as its input to decide what kind of change happened: `RollUp.TaskChanged(task, RunEvent? produced, warningCount)` switches on `TaskStatusChanged` / `WaitingChanged` (`RollUp.cs:136-149`), and `StatusCounts.Count(WaitingChanged)` takes the event type (`StatusCounts.cs:38`). The internal roll-up is thus keyed on the output message type.
- [verified] Consequence: `TaskInstance.StayReady` (`TaskInstance.cs:111-127`) makes a `TaskStatusChanged` Running→Ready that "the run never publishes", solely so the roll-up's counts move back. A public event type is constructed as an internal signal. `StayReady` also bypasses `CanMoveTo` (it assigns `Status = Ready` directly, l.124), and its doc calls it "the one move back a status makes", while `NodeStatus` docs (`NodeStatus.cs:4-5`), `NodeStatusRules.CanMoveTo` doc and ADR 0003 say a status only moves forward.
- [verified] `RollUp.HandOverChanged(SnapshotTaker)` (`RollUp.cs:206-215`) pushes into the taker: `RollUp` depends on `SnapshotTaker`, and `SnapshotTaker` docs name `RollUp` and `StepCore`. No code cycle (`SnapshotTaker` never calls `RollUp`), but both are wired through `StepCore.ChangeSinceLastEvent` (`StepCore.cs:987-992`), which must call `TakeCountsBeyondKept`, then `HandOverChanged`, then `Close`, in that order.
- [verified] `SnapshotTaker._sinceLastChange` is `Dictionary<int, object>` holding either a `NodeSnapshot` or a `TaskInstance`, told apart by cast (`SnapshotTaker.cs:45, 94`).
- [verified] Internal types are not exposed publicly: `Snapshot` and `NodeSnapshot` constructors are internal, setters are `internal init`, and `WithNodes`/`WithProgress`/`HasProgress`/`WarningsBeneath` are internal.

### Wiring
- [verified] `StepCore` constructor (`StepCore.cs:117-156`) builds `RollUp`, `SnapshotTaker` and `SnapshotJournal` and seeds the first nodes (task nodes from `TaskInstance.ToNodeSnapshot()`, group nodes from `RollUp.SnapshotOf`). `RunLoop` builds `CurrentSnapshot` (`RunLoop.cs:74`) and `HostedDelivery`. Construction lives in these two places.
- [verified] `NodeSnapshot` is constructed at 3 sites: `TaskInstance.ToNodeSnapshot` (`TaskInstance.cs:80`), `RollUp.SnapshotOf` (`RollUp.cs:123-127`) and the private copy constructor via `WithProgress` (`NodeSnapshot.cs:18-42, 285-286`). `Snapshot` is constructed at 2 sites: `SnapshotTaker.Take` (`SnapshotTaker.cs:130`) and `Snapshot.WithNodes` (`Snapshot.cs:290-291`, called only by `CurrentSnapshot.LayProgressOver`, `CurrentSnapshot.cs:98`).

### Is SnapshotTaker the only builder? How is structure shared?
- [verified] Yes, for a fresh snapshot. `SnapshotTaker.Take` is the only `new Snapshot(...)`. The one other producer is `Snapshot.WithNodes`, which a reader of `CurrentSnapshot.Current` uses to lay sampled progress over the published snapshot.
- [verified] Sharing: `ChunkedList<NodeSnapshot>` (`ChunkedList.cs`, 100 lines), with chunk size max(16, ceil(sqrt n)). `With(changes)` copies the chunk array and each touched chunk once (`ChunkedList.cs:68-...`). `_positions` (`FrozenDictionary`) and `SnapshotJournal` are shared by reference across every snapshot. `TaskCounts` is shared while unchanged (`StatusCounts._shown`, `StatusCounts.cs:16, 48`). Slot views (`LimitUse`, the limits dictionary) are shared while `Slots.Version` is unchanged (`SnapshotTaker.cs:57-60, 83-88, 123-127`).
- [verified] ADR 0015's "built as that event is published" holds: `StepCore.Publish` stores a `SnapshotChange` (counts plus a number of queued node changes, no node list) in the `Effect` (`StepCore.cs:975`), and `RunLoop` calls `StepCore.SnapshotAfter(change)` → `SnapshotTaker.Take` as it publishes (`RunLoop.cs:197`, `StepCore.cs:282`). Held starts that never publish are still taken and discarded to keep the queue in order (`StepCore.StartsNotRecorded`, `StepCore.cs:640-650`).

### Immutable views or references into engine-mutable state?
- [verified] `NodeSnapshot.Detail` / `Warnings` hold the `TaskInstance`'s lists by reference, but `TaskInstance` replaces them copy-on-append (`_warnings = [.. _warnings, kept]` l.222, `_detail = [.. _detail, ..]` l.395), so a list handed out is never mutated afterwards. `Dependencies` and `Limits` are the graph's `BuiltNode` lists (`Graph.cs:44-66`), built once.
- [verified] `TaskCounts` copies its tally (`TaskCounts.From` → `ToArray`, l.117). `Snapshot.Limits` is a `ReadOnlyDictionary` over a fresh dictionary per slot version (`Slots.LimitsIn`, `Slots.cs:54-64`).
- [verified] `Snapshot` has 13 lazy caches (`_failed` ... `_blockedByCause`, `Snapshot.cs:16-28`) filled by `LazyInitializer.EnsureInitialized`. Two threads that race can both compute a list; both lists are equal, so the race is benign [inferred].
- Conclusion [verified]: the snapshots are immutable views. No reference points at state the engine later mutates.

### Large types / long methods / parameters
- Over 200 lines: `RunEvent.cs` 362, `Snapshot.cs` 296, `NodeSnapshot.cs` 291, `HostedDelivery.cs` 268 (2 types), `SnapshotTaker.cs` 259, `RollUp.cs` 232. In the first three the bulk is XML docs.
- Methods over 40 lines: `SnapshotTaker.LayProgressOver` (`SnapshotTaker.cs:157-219`, about 63 lines, two passes, nesting 3).
- More than 4 parameters: the `Snapshot` internal constructor has 11 (`Snapshot.cs:30-41`). `SnapshotTaker` has 5 (primary constructor). `WaitingChanged` has 5 (internal).
- Bool parameters: `TaskCounts.OfOneTask(status, bool waiting, bool earlierSuccess)` (`TaskCounts.cs:120`) picks a flyweight (data, not behaviour). `WaitingChanged.Waiting` is a bool that means begin or end, and `PlainTextLines.cs:39-40` and `StatusCounts.Count` branch on it.
- `NodeSnapshot` private copy constructor (`NodeSnapshot.cs:18-42`) lists all 22 stored members by hand. A member added to `NodeSnapshot` must also be added here, in `TaskInstance.ToNodeSnapshot` (`TaskInstance.cs:80-96`) and possibly in `RollUp.SnapshotOf`, which makes 3 sites.

### Pass-through / shallow
- [verified] `Run : ISnapshotSource` forwards `Current` to `CurrentSnapshot` (`Run.cs:44`). `StepCore.Sampled` forwards to `SnapshotTaker.Sampled` (`StepCore.cs:167`). `StepCore.SnapshotAfter` forwards to `SnapshotTaker.Take` (`StepCore.cs:282`). `HostedDelivery.Publish` and `DropTheBusy` fan out to each `HostedReporter`. That makes 4 forwarding members (no wholly shallow type).
- [verified] `NodeStatusExtensions` (1 member, public) and `NodeStatusRules` (2 members, internal) split the questions asked of a status by visibility, not by topic (`NodeStatusRules.cs:3-6` says so).

## B. Accretion residue

### Where is a group's roll-up decided?
- [verified] **Logic: `RollUp` only.** `_groupStatusPrecedence` (`RollUp.cs:23-31`) plus `StatusOf` (`RollUp.cs:105-117`) is the one rule. "Settled with this change" is `StatusOf(group).IsSettled()` (`RollUp.cs:160`). Group counts and warnings are in `RollUp` as well (`CountMove`/`CountWait`/`CountWarnings`, l.151-191).
- [verified] `StepCore` asks rather than decides: `StatusAt` (`StepCore.cs:701-702`), `AnnounceSettledGroups` (l.544-550) and `_dependencies.Settled(group..., _rollUp.StatusOf(...))` (l.535). `SnapshotTaker` never inspects groups beyond `node.IsGroup` (skip, l.168). `TaskCounts` and `StatusCounts` hold numbers only. Spectre does not re-derive a group status: `GroupsPane.Mark` (`GroupsPane.cs:70-73`) is a display precedence (earlier-success > waiting > `StatusMark.For(node.Status)`), and it reads `node.Counts`.
- [verified] `NodeSnapshot.IsEarlierSuccess` (`NodeSnapshot.cs:110`), `IsWaiting` (l.250) and `IsWorking` (l.257) are derived from `Counts` uniformly for tasks and groups. That is a second, implicit part of the roll-up (a "group is waiting/earlier success" rule) living in `NodeSnapshot`, not in `RollUp`.
- [verified] The precedence rule is restated in prose in 3 doc comments: `RollUp.StatusOf` (l.99-104), `NodeSnapshot.Status` remarks (`NodeSnapshot.cs:80-84`) and `GroupSettled.Status` (`RunEvent.cs:202-205`).

### Why both StatusCounts and TaskCounts?
- [verified] `StatusCounts` is the mutable tally that only `RollUp` changes (`Move`, `Count`). `TaskCounts` is the immutable public copy, and `StatusCounts` caches the last copy until the next change (`StatusCounts.cs:48`). The split is mutable owner vs. immutable view. `StatusCounts` has 4 members and one consumer.
- [verified] The tally layout (status slots, then `EarlierSuccessesAt`, then `WaitingAt`, `TallyLength`) is defined on `TaskCounts` (`TaskCounts.cs:32-39`) and written directly by 3 types: `StatusCounts` (l.13-25, 31-40), `JournalFold.LastStatusCounts` (`JournalFold.cs:73-81`, stackalloc tally) and `TaskCounts.OfOne` (l.125-132). A change to the layout touches all three.
- [verified] `TaskCounts` is built 3 ways: from a `StatusCounts` tally, from the journal fold's tally, and as 9 static one-task flyweights (`TaskCounts.cs:22-26, 120-123`).

### NodeStatus sites across all of `src/` (93 code lines, 26 files), grouped by the question asked
Construction and assignment sites (not questions): `TaskOutcome.cs` 12, 17, 20, 27, 56, 75; `TaskInstance.cs` 49, 63, 99, 104, 124, 126; `StatusCounts.cs` 23-24; `TaskCounts.cs` 25-26; `JournalFold.cs` 123, 136; `RollUp.cs` 116.

1. **Is it settled?** One home, `IsSettled` (`NodeStatusExtensions.cs:19-20`). Callers: `StepCore.cs:342`, `StepCore.cs:495`, `RollUp.cs:160`, `TaskCounts.cs:80`, `NodeStatusRules.cs:12`. These 5 all use the one home. [verified]
   - Near-duplicate: `Snapshot.NeverReached` tests `Status is Pending or Ready` once `Ended` (`Snapshot.cs:204`). With nothing running at the end this amounts to `!IsSettled()`, written as a second pattern over the set [inferred].
2. **Is it running?** 8 sites, each a direct pattern: `TaskInstance.cs:74` (private `IsRunning`), `TaskInstance.cs:119`, `StepCore.cs:400, 432, 874` (`InstanceOf(task).Status is NodeStatus.Running`; `TaskInstance.IsRunning` is private, so these cannot use it), `SnapshotTaker.cs:173`, `CurrentSnapshot.cs:86`, `NodeSnapshot.cs:257`. [verified] `SnapshotTaker.cs:173` and `CurrentSnapshot.cs:86` ask it for the same reason: lay progress only over running tasks (see the duplicate below).
3. **Is it pending?** `StepCore.cs:131` (`_isPending` delegate), `StepCore.cs:686`. [verified]
4. **Did it fail?** `StepCore.cs:384` (block after a settle), `Snapshot.cs:152` (`Failed` list), `PlainTextLines.cs:33`. [verified]
5. **Is it succeeded?** `NodeStatusRules.cs:11` (requires is met), `JournalFold.cs:103, 129` (journal entry), `CountsText.cs:39` (the "(n earlier)" suffix), `TaskHarness.cs:245` (Testing), `TaskCounts.cs:94` (`Unsucceeded`), `StepCore.cs:717` (`InRun(Succeeded) == Tasks.Length`, which gives `RunOutcome.Complete`). [verified]
6. **Is it cancelled / blocked?** `Snapshot.cs:159`, `PlainTextReporter.cs:174` (`To: Blocked`, the blocked streak), `PlainTextLines.cs:32` (`Succeeded or Cancelled` share one line format). [verified]
7. **May it move?** `NodeStatusRules.CanMoveTo` (`NodeStatusRules.cs:20-25`) is the one home, called only from `TaskInstance.MoveTo` (l.370). `StayReady` bypasses it (above). [verified]
8. **Group precedence:** `RollUp.cs:23-31` only. [verified]
9. **Count of one status (indexer reads `counts[NodeStatus.X]`):** `StepCore.cs:194, 712, 717` (via `RollUp.InRun`), `PlainTextLines.cs:75`, Spectre `GroupsPane.cs:79-80`, `Header.cs:61`, `ProblemsPane.cs:72`, `StopBanner.cs:25`, `WorkingPane.cs:24`, `StatusBar.cs:22-26`, `Tally.cs:50-57`. "How many are running" is asked as `Counts[NodeStatus.Running]` at `PlainTextLines.cs:75`, `StopBanner.cs:25`, `WorkingPane.cs:24` and `StepCore.cs:194`. [verified]
10. **Display of each status (mark, name, order):** `StatusMark.For` is a 7-arm switch, the Spectre home (`StatusMark.cs:29-37`), used by `ProblemsPane`, `Summary`, `StatusBar`, `Tally`, `GroupsPane`, `WorkingPane`. `NameText.Of<T>` (`NameText.cs:7-9`) is generic `ToString().ToLowerInvariant()`. **The ordering of the whole set is spelled out at 4 sites:** `CountsText._lifecycleOrder = Enum.GetValues` (`CountsText.cs:8`), `TaskCounts._statuses = Enum.GetValues` (`TaskCounts.cs:20`), the Spectre `Tally.cs:50-57` hand-written 7-status list (succeeded, working, waiting, ready, pending, failed, blocked, cancelled), and `StatusBar.cs:21-27` (earlier, succeeded, failed, blocked, cancelled, working, waiting). The Tally and StatusBar orders differ. [verified]

Per-file counts of code lines matching `NodeStatus\.|IsSettled\(\)`: StepCore 11, RollUp 8, TaskInstance 8, StatusMark 8, Tally 7, TaskOutcome 6, NodeStatusRules 5, TaskCounts 5, StatusBar 5, JournalFold 4, PlainTextLines 4, ProblemsPane 4, Snapshot 3, Summary 3, GroupsPane 2, StatusCounts 2, WorkingPane 2, and 1 each in CountsText, CurrentSnapshot, NodeSnapshot, NodeStatusExtensions, PlainTextReporter, SnapshotTaker, Header, StopBanner, TaskHarness.

### Other repeated logic
- [verified] **The progress overlay is implemented twice.** `SnapshotTaker.LayProgressOver` (`SnapshotTaker.cs:157-219`, loop side, with per-step sampling) and `CurrentSnapshot.LayProgressOver` (`CurrentSnapshot.cs:80-99`, reader side). Both skip non-running nodes, call `WithProgress(samples[position].Read())` and keep only changed nodes by `ReferenceEquals`. Each also keeps its own "has the sample changed" check: `_laid[position].Version` in the taker, and the sum of versions plus `_lastRead` in `CurrentSnapshot`.
- [verified] **Event-type switches over `RunEvent`** (closed set of 9), 9 sites: `RollUp.cs:138-146` (change kind), `StepCore.cs:495`, `PlainTextLines.cs:24-55` (the full switch), `PlainTextReporter.cs:167, 174, 189`, `Spectre/Display.cs:49, 58-61`, `Spectre/AutoReporter.cs:20`, `Spectre/HeardEvents.cs:21`, `TaskHarness.cs:331`. Reporters switching on event type is the intended use. `RollUp` is the one engine-side consumer that classifies changes by event type.

### Events: records vs. classes; positional?
- [verified] All 9 concrete events are `public sealed record` deriving from `public abstract record RunEvent` (`RunEvent.cs:29, 45, 64, 102, 141, 189, 246, 282, 320, 340`). None is positional: each has an internal constructor and get-only properties, and the base keeps closure through `private protected abstract void ClosedToOutsideDerivation()` (l.39-41). `ReporterError` is a non-positional sealed record too. No event is a class.
- [verified] Being records, they publish compiler-generated members, all listed in `PublicAPI.*.txt`: `Equals(T?)`, `Equals(object?)`, `GetHashCode`, `ToString`, a public `<Clone>$` on each concrete event, the protected copy constructor `RunEvent(RunEvent original)`, and `==`/`!=` on `ReporterError`. Outside code can therefore copy an event with `with { }`, so not every instance is one Dagline created [inferred from `<Clone>$` being public]. Value equality compares `NodeSnapshot`, `TaskCounts`, `ISnapshotSource` and `Exception` members by reference, since those types do not override `Equals` [inferred].

### ADR 0010 checks
- [verified] "Progress is never an event": no event carries `StatusText`/`Count`/`Total`. "Status of a group before it settles is never an event": only `GroupSettled` exists.
- [verified] "An event carries everything needed to print a line about it": `PlainTextLines` needs the snapshot to print `DrainRequested`, `StopRequested` and `GraceEnded` (running count, `PlainTextLines.cs:41-45, 75`), `RunStarted` (counts, set-asides, journal, l.26-30, 77-97) and `RunEnded` (`snapshot.Started`, l.53). `GroupSettled` does not carry the warnings beneath (`RunEvent.cs:216-217`). So, for 5 of 9 events, the plain-text line takes its data from the snapshot handed alongside.

### Snapshot members (53) and who asks them in the repository
Askers searched: Spectre, `PlainTextLines`/`PlainTextReporter`, Dagline.Testing, samples.

**No asker in the repository (6 of 53; Snapshot.Outcome is listed under the askers below, with its check):**
- `Snapshot.TryGetNode`: tests only (`SnapshotTests:162,176`, `GraphDiffersFromJournalTests:30`).
- `Snapshot.EarlierSuccesses` (the list): tests (`SnapshotAnswerTests:134-136`) and docs recipes (`docs/articles/reporters.md:114,134,155,177`, `testing-your-tasks.md:244`). Every reporter asks `Counts.EarlierSuccesses` instead. Added by #111.
- `NodeSnapshot.Dependencies`: tests (`ArgumentTests:120`, `DependencyTests:38`) and docs (`reporters.md:116`).
- `NodeSnapshot.Limits`: tests (`LimitUseTests:146`, `LimitTests:271`) and docs (`defining-a-graph.md:206`). Spectre's `Header` reads `Snapshot.Limits`, not the node's.
- `NodeSnapshot.IsWorking`: tests (`SnapshotAnswerTests:78-81`, `TaskCountsTests`) and docs (`reporters.md:163`, `defining-a-graph.md:328`).

**Askers of the other 48 (one or two examples each):**
- Snapshot:
  - Started, Ended: `Header:40`, `Summary:41`.
  - Outcome: none on Snapshot. Reporters read `RunEnded.Outcome` (`Summary:32`, `PlainTextLines:109`). [verified: no `snapshot.Outcome` hit.] **Counted as asked? No.** That makes **6 with no asker**.
  - Drain: `StopBanner:31`.
  - Stop: `StopBanner:26`.
  - Nodes: `GroupsPane:21-94`, `TaskLine:18`.
  - Counts: `Header:38`, `Tally:46`.
  - RunningTasks: `Header:53`.
  - Limits: `Header:55`.
  - Journal: `Header:23`, `PlainTextLines:29`, `TaskHarness:239`.
  - SetAside: `Summary:146`, `PlainTextLines:89`.
  - JournalPathsNotInGraph: `Summary:135`.
  - JournalPathsNotInGraphUnsucceeded: `Summary:153`, `PlainTextLines:99`.
  - Failed: `ProblemsPane:86`.
  - Cancelled: `ProblemsPane:40`.
  - Waiting: `WaitingPane:26`.
  - Working: `WorkingPane:25`.
  - NeverReached: `Summary:72`.
  - Blocked: `ProblemsPane:78` (`.Count` only).
  - WarningCount: `Tally:48`.
  - WithWarnings: `Summary:93,99` (`.Count` only).
  - WithWarningsInThisRun: `Summary:104`.
  - EarlierSuccessesWithWarnings: `Summary:98`.
  - `this[]`: `TaskHarness:269`.
  - TryGetBlocked: `ProblemsPane:89`, `Summary:169`.
- NodeSnapshot:
  - Path: everywhere.
  - Title: `GroupsPane:67`.
  - IsGroup: `GroupsPane:109`, `TaskLine:18`.
  - Status: `GroupsPane:73`, `PlainTextLines:145`, `TaskOutcome:17`.
  - Counts: `GroupsPane:63`.
  - IsEarlierSuccess: `GroupsPane:71`.
  - Failure: `Summary:181`.
  - BlockedBy: `PlainTextReporter:174`.
  - Message: `ProblemsPane:97`.
  - Detail, DetailOmitted: `Summary:195`.
  - Warnings, WarningsOmitted: `Summary:108`.
  - WarningCount: `GroupsPane:81`.
  - StatusText: `WorkingPane:61`.
  - Count, Total: `DisplayText:68`, `WorkingPane:72` (property patterns).
  - WaitingSince: `WaitingPane:26,60`.
  - WaitingText: `WaitingPane:52`.
  - IsWaiting: `GroupsPane:72`, `TaskHarness:269`.
  - Started: `WorkingPane:66`.
  - Settled: `ProblemsPane:110`.
  - Ran: `Summary:183`.

Summary: **6 of 53 have no asker in the repository**: TryGetNode, Snapshot.EarlierSuccesses, Snapshot.Outcome, NodeSnapshot.Dependencies, NodeSnapshot.Limits, NodeSnapshot.IsWorking. Two of these (`Snapshot.Outcome`, `NodeSnapshot.Dependencies`) hold facts rather than answering questions by a core rule, so the CODING_STANDARDS "smallest surface" test applies to them differently [inferred].

### Other residue
- [verified] `ReporterError.Event` is nullable "for a reason that belongs to no one event, which no run does yet" (`ReporterError.cs:20-23`). The only path to null is `HostedReporter.DropIfBusy` when no call is in progress and the queue is empty (`HostedDelivery.cs:222`). That state looks unreachable for a reporter that is not finished [inferred].
- [verified] History-narrating comments: grepped the slice for `now|instead of|used to|old engine|was|no longer|previously` in `//` comments. None narrate history. The 20 `//` comments explain constraints.
- [verified] `TaskCounts` doc (`TaskCounts.cs:8-12`) names 4 places that hold counts, including `JournalSummary.Counts` "with no waiting and no earlier successes": one public type serves both a live run and a journal listing.

## C. State and side effects

- [verified] Run without I/O or a clock: `RollUp`, `StatusCounts`, `TaskCounts`, `SnapshotTaker`, `Snapshot`, `NodeSnapshot` and `ChunkedList` are pure in-memory. `HostedDelivery` needs an `IRunHost`. ADR 0015 provides it, and tests use `ManualHost` from Testing.
- Shared mutable state and its synchronisation:
  - `CurrentSnapshot._publication` and `_lastRead`: `volatile` references to immutable records. Written by the loop (`Publish`) and by any reader (`_lastRead` cache). The two-field race is avoided by packing both into one `Publication` (`CurrentSnapshot.cs:27-30, 102`). A racing `_lastRead` write is benign [inferred].
  - `TaskSample` (outside the slice): `Lock` + `Volatile.Read(_version)` (`TaskSample.cs:27, 40`). Task threads write it; the loop (`SnapshotTaker`) and readers (`CurrentSnapshot`) read it.
  - `Snapshot` lazy caches: `LazyInitializer` (see A).
  - `HostedReporter`: `Lock _gate` over queue, flags and `_inCall`. `HostedDelivery._unfinished` uses `Interlocked.Decrement` with +1 for the completion (`HostedDelivery.cs:19-27, 81-90`). The `_dropped` CTS is signalled through `host.Signal` outside the gate (l.250-258).
  - `SnapshotTaker`, `RollUp`, `StatusCounts`: not thread-safe, loop-only (stated in docs, `SnapshotTaker.cs:19`, `RollUp.cs:17`). No static mutable state in the slice. The static flyweights in `TaskCounts` are immutable.
- Temporal coupling (enforced by convention, not by the types):
  - `SnapshotTaker.Take(change)` requires the oldest untaken change (`SnapshotTaker.cs:109`). Order is kept only by the FIFO `_untaken` queue and by `StepCore.StartsNotRecorded` taking and discarding held changes (`StepCore.cs:640-650`).
  - `StepCore.ChangeSinceLastEvent` must call `TakeCountsBeyondKept` → `RollUp.HandOverChanged` → `SnapshotTaker.Close` (`StepCore.cs:987-992`).
  - `BeginStep` must precede the first `Take` of a step for one-sample-per-step (`StepCore.cs:218, 290`).
  - `StepCore.TakeSnapshot` requires that "the snapshot of every event published so far must have been built first" (`StepCore.cs:285-288`).
  - `HostedDelivery.Errors` is valid only after `done` (`HostedDelivery.cs:30-34`).
  - `CurrentSnapshot.Current` assumes a first `Publish` (`_publication!`, l.38).
- Cross-cutting: reporter failure handling is structural (one `catch` in `HostedReporter.DeliverAsync`, l.172-177). Status-transition validation is in one place (`TaskInstance.MoveTo` via `CanMoveTo`), with the `StayReady` exception.

## Not covered
- `StepCore`, `RunLoop`, `Effect` and `TaskInstance` beyond the lines listed (another slice).
- `BlockedTasks.Among`, `Slots` internals, `TaskSample` internals, and the rest of `ChunkedList.With` beyond l.80.
- Spectre layout logic beyond its status and snapshot reads. Docs content checked only for the askers of the 6 unasked members.
- Whether the duplicated orderings in Tally and StatusBar are deliberate display choices.
- No build or test run; test counts not taken (not asked).
