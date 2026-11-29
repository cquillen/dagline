# 08b: Change locality for four plausible future changes

Snapshot: a checkout of `main` (e400198). Read-only; nothing built.

## How I searched

- `grep -rn -i 'warning'` over `src/` and `tests/Dagline.TestSupport` (*.cs, obj excluded), then each hit read; same for `drain`,
  `StopRequester\.`, `RunSettings|GracePeriod`, `Held|FullLimit`, `DependencyKind|IsAfter`, `TaskSettledEntry`.
- Every pattern match over the event types: `grep -E '(RunStarted|TaskStatusChanged|WarningAdded|WaitingChanged|GroupSettled|DrainRequested|StopRequested|GraceEnded|RunEnded) *\w* *=>|case …|is …'`
  over `src`, `tests/Dagline.TestSupport`, `samples`. Also `grep 'RunEvent\b'` in Spectre, Testing, Loop, TestSupport.
- `grep 'nothing new|starts nothing|start nothing'` over `src` and `docs/articles` (22 hits).
- Full reads: `Loop/StepCore.cs`, `Loop/Input.cs`, `Loop/TaskSample.cs`, `Loop/LoopTaskRun.cs`, `TaskInstance.cs`, `JournalEntry.cs` (settle entry),
  `RunSettings.cs`, `StopBanner.cs`, `Spectre/Summary.cs` (to line 125), `HeardEvents.cs`, `PlainTextLines.cs` (15-140, 242-264),
  `EventLine.cs`, `JournalLine.cs`, `Testing/TaskOutcome.cs` (1-55), `UnmetDependencies.cs`, `HeldTasks.cs` (1-170).

"Same kind" means the edit is the same mechanical move (copy a field one hop, add a switch arm, restate a rule) as another row.

---

## Change 1: a new kept report on a task's outcome ("links", kept like warnings)

Warnings travel: `TaskContext.AddWarning` → `LoopTaskRun.Warn` → `TaskSample.KeepWarning` (cap + count beyond kept) → `Input.WarningKept`
→ `StepCore.Apply` arm → `TaskInstance.Warn` → `TaskInstance.ToNodeSnapshot` → `NodeSnapshot` → `TaskSettledEntry.Of` → journal →
`TaskInstance.EarlierSuccess` → `Snapshot.With…` lists → two summaries → `Testing.TaskOutcome`. [verified, each hop read]

| File | Kind of edit | Same kind as another row? | Genuinely new? |
|---|---|---|---|
| `src/Dagline/TaskContext.cs:159` | new public `AddLink(label, url)` + argument checks | no | **yes** (API shape, validation) |
| `src/Dagline/Link.cs` (new) | new public value type for a labelled URL | no | **yes** |
| `src/Dagline/Loop/LoopTaskRun.cs:31-38` | new `Link` method: ask sample whether kept, post input, `PostIfChanged` | A: mirrors `Warn` | no |
| `src/Dagline/Loop/TaskSample.cs:31-33,78-98,147,186` | `_linksKept`, `_linksBeyondKept`, `KeepLink`, widen `TakeCountsBeyondKept` and `CountsBeyondKept` struct | A: third copy (warnings, detail already) | no |
| `src/Dagline/Loop/Input.cs:13,110,140` | new `InputKind.LinkKept`, factory; check `IsTimed` list | B: closed-set arm | no |
| `src/Dagline/Loop/StepCore.cs:238` | new `case InputKind.LinkKept` → `Report(...)` | B: closed-set arm | no |
| `src/Dagline/TaskInstance.cs:36-38,61-72,80-95,191-206,214-225` | field + omitted + beyond-taken fields; `EarlierSuccess` initialiser; `ToNodeSnapshot` initialiser; third block in `TakeCountsBeyondKept`; `Link` method | C: field copy (×2 in file) and A: third kept/omitted block | no |
| `src/Dagline/NodeSnapshot.cs:18-40,172-177` | public `Links`, `LinksOmitted`; **and** the hand-written copy constructor | C: field copy (copy ctor is a second copy site in the same type) | no |
| `src/Dagline/JournalEntry.cs:84-108` | positional param on `TaskSettledEntry` + `Of()` copy; must default for format-1 journals that lack it | C: field copy | partly (back-compat default) [inferred] |
| `src/Dagline/JournalFile.cs:34` | maybe bump `_version`; `docs/articles/compatibility.md` promise | no | judgement [inferred] |
| `src/Dagline/Snapshot.cs:26-28,221-249` | `WithLinks`, `WithLinksInThisRun`, `EarlierSuccessesWithLinks` (warnings have exactly these three) | D: mirror of warning lists | no |
| `src/Dagline/PlainTextLines.cs:159,242-264` | new summary section mirroring `Warnings(snapshot)` | D/E: mirrors warning section | **yes** (wording) |
| `src/Dagline.Spectre/Summary.cs:26,91-118` | new `Part(Links(...))` mirroring `Warnings` | E: same section, second reporter | **yes** (styling) |
| `src/Dagline.Testing/TaskOutcome.cs:21,54` | copy `task.Links` into a new property | C: field copy | no |
| `src/Dagline/PublicAPI.Unshipped.txt` | TaskContext.AddLink, Link type, NodeSnapshot.Links/LinksOmitted, Snapshot lists | — | — |
| `src/Dagline.Testing/PublicAPI.Unshipped.txt` | TaskOutcome.Links | — | — |
| docs: `writing-tasks.md`, `reporters.md`, `journals.md`, `testing-your-tasks.md`, `terminal-ui.md`; `CHANGELOG.md` | prose | — | — |

Not needed: the settle event (`TaskStatusChanged` carries the `NodeSnapshot`, `TaskInstance.Moved`), `JournalFold`/`Continuation`
(they hold the whole `TaskSettledEntry`, `JournalFold.cs:22,125`, `Continuation.cs:21,69`), `JournalLine.cs`, `EventLine.cs`,
`RecordingReporter.cs` (none reads warnings beyond `EventLine.cs:25`, which is for `WarningAdded`). `RollUp` only if links are counted
beneath groups as warnings are (`RollUp.cs:38-39,136-188`). [verified]

**Totals.** 12 existing production .cs files edited + 1 new type; plus 2 PublicAPI files, ~5 doc pages, CHANGELOG.
Repeated same-kind edits: **C field copy ×5 sites in 4 files** (TaskInstance ×2, NodeSnapshot copy ctor, TaskSettledEntry.Of,
Testing.TaskOutcome); **A kept/omitted cap ×3 files** (TaskSample, TaskInstance, LoopTaskRun) where warnings and detail already
duplicate it (`KeepWarning` vs `KeepDetail`, TaskSample.cs:78-128; two near-identical blocks in `TaskInstance.TakeCountsBeyondKept`,
191-206); **B closed-set arm ×2 files**; **D/E mirrored summary ×3 files**. Roughly 13 of ~16 code edits are repeats; 3 are new
behaviour (API, two renderings). [verified counts of sites; judgement on "same kind"]

**Owner that would hold the spread knowledge.** Two concepts: (1) "a task's outcome" as one value (message, detail, warnings, …)
that `TaskInstance`, `NodeSnapshot`, `TaskSettledEntry` and `Testing.TaskOutcome` each copy field by field today; (2) "a kept list
with an omitted count and a cap" (warnings and detail already, links would be third), now spread over TaskSample + TaskInstance +
LoopTaskRun + NodeSnapshot pairs (`Warnings`/`WarningsOmitted`, `Detail`/`DetailOmitted`). [inferred]

---

## Change 2: run option "stop on first failure" (failed, not blocked → stop with `By = Dagline`)

| File | Kind of edit | Same kind? | New? |
|---|---|---|---|
| `src/Dagline/RunOptions.cs` | new `bool StopOnFirstFailure { get; init; }` + XML doc | F: option plumbing | **yes** (the option) |
| `src/Dagline/RunSettings.cs:9,24-42` | new param, copied in `From`; a bool needs no check (the comment says this is "the one place the options are checked", line 18) | F | no |
| `src/Dagline/Loop/StepCore.cs:117-125` | read setting into a field | F (same as `_gracePeriod`, line 124) | no |
| `src/Dagline/Loop/StepCore.cs:556-564` (`StartWhatFits`) or `AfterTheSettlesAreWritten` 518-537 | `if (option && a task failed in this settle && !HasStopped) Stop(StopRequester.Dagline)`; must come after the settle write lands, so not in `BodyEnded` 383-386 | no | **yes** (the rule) |
| `src/Dagline/StopRequester.cs` | XML doc says Dagline = "the run's journal could no longer be written"; either a new enum value or a reason on `StopState`/`StopRequested` | no | **yes** (who/why) |
| `src/Dagline/PlainTextLines.cs:126-138` | `StopRequester.Dagline => "…, journal write failed"` (constant line 16); needs a second wording | G: Dagline→journal wording | no |
| `src/Dagline.Spectre/StopBanner.cs:48-50` | `if (stop.By is StopRequester.Dagline)` prints "the journal could not be written" | G | no |
| `PublicAPI.Unshipped.txt` (Dagline) | option, maybe enum value/reason | — | — |
| docs: `running-and-stopping.md:322`, `reporters.md:28,183`; CHANGELOG | prose naming Dagline = journal failure | — | — |

**Totals.** 6–7 production files. Same-kind repeats: F option plumbing ×3 (RunOptions → RunSettings → StepCore ctor; GracePeriod follows the
same 3 hops plus `RunLoop.cs:67`); G ×2 reporters that **each independently decide** "`StopRequester.Dagline` means the journal write
failed" (PlainTextLines.cs:131, StopBanner.cs:48-50). That is a duplicated interpretation, not just similar code: adding a second
Dagline-originated stop makes the Spectre banner print a false reason unless edited (it has no default arm; it is an `if`). The
plain-text `switch` throws `ArgumentOutOfRangeException` for an unknown value (line 132), so a new enum value at least fails loudly
there. [verified]

Good locality: the "Dagline stops the run" decision already has one chokepoint, `StartWhatFits` lines 560-564 (`_writeFailure` →
`Stop(StopRequester.Dagline)`); a failure rule fits beside it. [verified]

**Owner.** The *reason* for a stop belongs on `StopState`/`StopRequested` (a stop reason the core sets), so reporters print it instead
of reconstructing it from `By`. [inferred]

---

## Change 3: a "task held" event (a ready task first turned away by a full limit)

| File | Kind of edit | Same kind? | New? |
|---|---|---|---|
| `src/Dagline/RunEvent.cs` | new `public sealed record TaskHeld : RunEvent` (path, limit name) | no | **yes** |
| `src/Dagline/Loop/StepCore.cs:601-604` | in the `else` of the walk, `Publish(new TaskHeld(_now, task.Path, _graph.LimitNames[full]))` | no | **yes**; ordering decision: starts in the same walk are *held* until the write (`Hold`, 597), so a `TaskHeld` published at once would precede earlier-positioned starts [verified mechanics, inferred consequence] |
| `src/Dagline/PlainTextLines.cs:24-55` | new arm; switch has `_ => []` (line 54), so a missing arm prints nothing silently | H: event→line arm | **yes** (wording) |
| `tests/Dagline.TestSupport/EventLine.cs:21-35` | new arm; default `_ => runEvent.ToString()` hides a missing arm | H | no |
| `src/Dagline.Spectre/HeardEvents.cs:19-23` | only if the display is to show held tasks; default `_ => this` | H | optional |
| `src/Dagline/PublicAPI.Unshipped.txt` | ~10 lines for a sealed record (type, ctor-less props, Equals×2, Clone, GetHashCode, ToString, ==, !=) as `WarningAdded` has (Shipped 299-302, 364-367, 375) | — | — |
| `docs/articles/reporters.md:20-30` (event table) and `:50` (step ordering); CHANGELOG | prose | — | — |

Not needed: `RecordingReporter.cs` (only `RunStarted`/`RunEnded`, lines 67,72), `PausedReporter`, `Display.cs` (redraws on any
event; only `RunStarted`/`RunEnded` special, 58-61), `RollUp.TaskChanged` (switch on `TaskStatusChanged`/`WaitingChanged`, no default
needed, 138-145), `HostedDelivery`, Testing. "First" is one site: a held task is handed out by `HeldTasks.First` only when all its
limits have room (HeldTasks.cs first/`FullLimitAmong`), so the `else` branch is reached only for a task not yet held. [verified]

**Totals.** 2–3 production files (RunEvent, StepCore, PlainTextLines; +HeardEvents if shown). Same-kind repeats: H ×2–3 (one in test
support). Low shotgun. Hazard: every `RunEvent` switch has a silent default (PlainTextLines `_ => []`, EventLine `ToString()`,
HeardEvents `this`), so the compiler flags no site. Naming hazard: in `StepCore` "hold/held" already means two things in the same
method: `Hold(RunEvent)`/`_heldEvents`/`PublishHeld` (publishes held back for a write) and `_held` (`HeldTasks`, limit-turned-away
tasks), lines 62, 591, 597, 603, 978-984. [verified]

---

## Change 4: *after* tasks also run during a drain (reversing ADR 0004 for drains)

Where it is decided [verified]:
- `StepCore.IsEndingEarly` (line 192: `Draining or Stopping`) is the single production predicate. It drives **three** rules at once
  (comment line 191): start nothing (`StartWhatFits` 566-570), end once nothing runs while ignoring ready tasks (`EndIfDone` 712),
  and outcome `Stopped` (`EndIfDone` 718). Reversing the start rule for drains needs all three unpicked.
- Nothing else in `src/` decides it: no reporter, Testing or Spectre type checks drain-start behaviour.

| File | Kind of edit | Same kind? | New? |
|---|---|---|---|
| `src/Dagline/Loop/StepCore.cs:191-192,556-570,666-675,710-718` | split `IsEndingEarly`; during a drain walk only after tasks; `EndIfDone` must wait while an after task is ready or can still become ready | no | **yes** |
| `src/Dagline/HeldTasks.cs` / `_ready` set in StepCore | both are ordered by position only, with no notion of dependency kind; a drain walk that skips non-after tasks needs a filter or a second ready set (and `_ready.Remove` at 582-585 assumes every walked task leaves `_ready`) | no | **yes** [inferred] |
| `src/Dagline/BuiltNode.cs:85` / `Graph` | no "is an after task" property exists; `Upstream.Kind` per upstream only; the only derived "after" relation is in `Continuation.cs:129-134` (set-asides) | would be a second "what is after" computation | **yes** (definition: any after upstream? all?) |
| XML docs restating the rule: `RunEvent.cs:227`, `Run.cs:69`, `Input.cs:62`, `ConsoleStop.cs:16` | prose | I: restated rule ×4 | no |
| `PlainTextLines.cs:41`, `StopBanner.cs:34-41` | "letting N running finish" becomes incomplete | I | wording |
| docs: `concepts.md:87`, `getting-started.md:95,102,149`, `running-and-stopping.md:205,247-253`, `terminal-ui.md:138`, `writing-tasks.md:286`; ADR 0004 (line 7) and 0014; CHANGELOG | prose | I | — |

**Totals.** Decision: **one production place** (StepCore, plus its HeldTasks/ready structures and a new "after task" fact on the
graph). Rule restated in 4 src XML docs + 2 reporter wordings + ~9 doc-article passages + 2 ADRs. The code change is concentrated; the
prose is the shotgun. Coupling hazard: one boolean bundles "may start", "may end with ready tasks" and "outcome is stopped".
**Owner.** `StepCore.Life` (lines 48-54, 179-185) is already "the one answer to 'may anything start?'"; a per-life `MayStart(task)`
there would own it. "Is an after task" belongs on `BuiltTask`. [inferred]

---

## Closed sets that need arms at several sites [verified]

| Closed set | Sites that switch on it | Default arm? |
|---|---|---|
| `RunEvent` subtypes (9) | PlainTextLines.About 24-55; EventLine 21-35 (test); HeardEvents 19-23; RollUp.TaskChanged 138-145; Display.Draw 58-61; PlainTextReporter 167-189; RecordingReporter 67-72 | silent defaults everywhere (`[]`, `ToString()`, `this`, none) |
| `InputKind` (17) | Input enum + factory + `IsTimed` list (140-141); StepCore.Apply 230-271 (throws on unknown); RunLoop for loop-only kinds | throws |
| `StopRequester` (2) | PlainTextLines 128-133 (throws); StopBanner 48 (`if`, no else) | mixed |
| `AfterWrite` (private) | StepCore `Written` 918-934 and `Continue` 939-957 | local only |
| `RunOutcome` | Spectre Summary.Outcome 32-38 (throws); EndIfDone | — |

Change 1 adds an `InputKind` (2 files); change 2 a `StopRequester` value or reason (2 reporter sites); change 3 a `RunEvent` (2–3 sites,
all silent).

## Not covered

- `EffectKind` and `NodeStatus` switches (no change here adds one).
- Sample code (`samples/`) and test projects beyond the three support files named.
- Whether journal format must bump for change 1 (only read `JournalFile.cs:34` and `compatibility.md:36-44`).
- Exact JSON default behaviour of source-generated positional records with a missing property (not run).
