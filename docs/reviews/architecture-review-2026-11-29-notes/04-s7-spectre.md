# S7 `src/Dagline.Spectre` — module scan (steps 4, 7, 9)

Snapshot: e400198. All 25 `.cs` files read in full (1,877 lines). Compared against `src/Dagline/PlainTextLines.cs`, `CountsText.cs`,
`DurationText.cs`, `ProblemsText.cs`, `LineBreaks.cs`, `Snapshot.cs` (member list), `NodeSnapshot.cs` (member list), ADR 0010 and 0012.

## How I searched
- `wc -l src/Dagline.Spectre/*.cs`; `cat -n` of every file.
- Console/terminal touch: `grep -nE "IAnsiConsole|Console\.|TextWriter|AnsiConsole" src/Dagline.Spectre/*.cs`.
- Closed-set switches: `grep -nE "switch|is (not )?(RunStarted|RunEnded|WarningAdded)|RunOutcome\.|StopRequester\.|FailureKind\." *.cs` and
  `grep -noE "NodeStatus\.[A-Za-z]+" *.cs | uniq -c`.
- History comments: `grep -niE "\b(now|instead of|used to|old engine|was|no longer|anymore|previously|legacy)\b"` restricted to comment lines.
- Option/API callers: grep of `PlainText =`, `Display = `, `Ascii = `, `Console = `, `TimeProvider = `, `DisplayMode.`, `SpectreReporter.Create`
  over `samples tests benchmarks docs`.
- Snapshot answers: `grep -nE "public .*(Children|NeverReached|Working|Waiting|Blocked|...)"` over core snapshot files.
- `InternalsVisibleTo` over all `*.csproj/*.props/*.targets`.
- Tests: `grep -c "\[Test\]"` / `"\[Arguments("` in `tests/Dagline.Spectre.Tests`: 67 `[Test]`, 14 `[Arguments(` (DrawingTests 5, SmallTerminalTests 5, SpaceTests 4).

## A. Structure

### Types (lines; uses → used by) [verified]
| Type | Lines | Role | Uses | Used by |
|---|---|---|---|---|
| `SpectreReporter` (public static) | 74 | `Create(options)` → `new AutoReporter` | AutoReporter | samples (2), tests |
| `SpectreOptions` (public record) | 57 | 5 init props: PlainText, Display, Ascii, Console, TimeProvider | — | AutoReporter |
| `DisplayMode` (public enum) | 22 | Auto/Force/Never | — | AutoReporter |
| `AutoReporter` | 42 | on `RunStarted` chooses Display or core `PlainTextReporter`, forwards every event | Display, Terminal, Glyphs, PlainTextReporter, `Console` static | SpectreReporter |
| `Display` | 179 | IReporter: alt screen, 250 ms timer, fallback to plain text, abandon on token | Terminal, Frame, Summary, HeardEvents, PlainTextReporter, DisplayText | AutoReporter |
| `Terminal` | 92 | the only writer to `IAnsiConsole`: CSI sequences, Draw/Print/enter/leave | StyledLine, Spectre `Segment`/`IRenderable` | Display |
| `Frame` | 64 | builds a frame: header, banner, groups, 3 panes, cut | Header, StopBanner, GroupsPane, TaskLine, PaneRows, Working/Waiting/ProblemsPane, StyledLine | Display |
| `Header` | 69 | 3 top lines: title/journal, %/elapsed, bar, tally + cap/limits/held | StyledLine, Tally, StatusBar, DisplayText, Palette | Frame |
| `StopBanner` | 61 | DRAINING / STOPPING line | DisplayText, Palette | Frame |
| `GroupsPane` | 114 | group rows with child cells or bar, totals | PaneRows, PaneTitle, StatusMark, StatusBar, TaskLine, DisplayText | Frame |
| `WorkingPane` | 83 | working tasks with progress bar | TaskLine, StatusMark, PaneRows, PaneTitle, DisplayText | Frame |
| `WaitingPane` | 61 | waiting tasks, longest first, max 5 | same | Frame |
| `ProblemsPane` | 124 | failures, cancelled, latest 3 warnings | HeardEvents' warnings (param), StatusMark, TaskLine, PaneRows | Frame |
| `PaneRows` | 58 | record struct + row-sharing rule + `Shown` | — | Frame, panes |
| `PaneTitle` | 15 | one method: `── Title ───` | StyledLine | 4 panes |
| `TaskLine` | 42 | shared line parts: path column, time pin, "more", message | StyledLine, DisplayText | panes, Summary |
| `StatusMark` + `Mark` | 49 | status → glyph+style (the #65 "one home") | Glyphs, Palette | Tally, StatusBar, panes, Summary |
| `Glyphs` | 68 | record of 14 glyph strings, Unicode/Ascii sets, `Text()` ASCII-folding | — | everywhere |
| `Palette` | 34 | static `Style`s | Spectre `Style`/`Color` | everywhere |
| `StatusBar` | 42 | proportional bar from `TaskCounts` | StatusMark, DisplayText | Header, GroupsPane |
| `Tally` | 62 | per-status counts line, `Short`/`Long` | StatusMark, DisplayText | Header, Summary |
| `Summary` | 240 | the end-of-run summary lines | Tally, StatusMark, TaskLine, DisplayText | Display |
| `DisplayText` | 75 | number, count, duration, time, progress, OneLine, Repeat | Glyphs | 13 files |
| `StyledLine` + `StyledSpan` | 126 | immutable span list, cell width, Fit/PadTo/Spread/PinRight | Spectre `GetCellWidth` | everywhere |
| `HeardEvents` | 24 | immutable record: last 3 `WarningAdded` | — | Display, Frame |

### Frame building vs terminal driving [verified]
- `IAnsiConsole` is touched by exactly 2 types: `AutoReporter.cs:11,40` (creates the default console; reads `Profile.Capabilities.Ansi`)
  and `Terminal.cs:15,30,79` (size and every write). `System.Console` static: `AutoReporter.cs:30` (`Console.Out`), `:40`
  (`Console.IsOutputRedirected`). `TextWriter`: `Display.cs:12,129-130` (failure line, flush) and passed to `PlainTextReporter`.
- No frame/pane/summary type references `IAnsiConsole`, `Console` or `TextWriter`. The separation #61 asks for holds; all are `internal`.
- The frame side does use Spectre.Console types: `Style`/`Color` (Palette, StopBanner `_badge`, StatusBar, StatusMark), `Size` (Frame.Build
  parameter, Terminal.Size) and `GetCellWidth` (StyledLine:125). ADR 0012 says Spectre is "for styling only"; cell measurement and
  `Segment`/`IRenderable` rendering (Terminal:83-91) are also used, and `IAnsiConsole` is on the public options.
- ADR 0012: "A frame depends only on the snapshot and the size of the terminal." `Frame.Build(snapshot, size, now, glyphs, heard)` (Frame.cs:27)
  also depends on the clock time, the glyph set and `HeardEvents` (event-derived state). [verified]

### Direction / leakage / wiring [verified]
- Composition root: `AutoReporter.Choose` (AutoReporter.cs:28-34) is the only `new` of Display/Terminal/PlainTextReporter. Display news a
  second `PlainTextReporter` on fallback (Display.cs:128). Everything else is static classes; no scattered factories.
- `AutoReporter` constructs the default `AnsiConsole` in a field initializer (line 11) even when `DisplayMode.Never` or redirected output
  will choose plain text.
- `UsesDisplay` (AutoReporter.cs:40) checks `Console.IsOutputRedirected` (process stdout) even when `options.Console` is a different console:
  with `Auto` and a custom console the decision mixes two consoles. [verified code; effect inferred]
- `StopBanner.cs:40-41` hardcodes "Ctrl+C again to stop" with comment "ConsoleStop turns the second Ctrl+C into a stop": the banner assumes
  the app wired `ConsoleStop`; a drain the app requests itself shows the same text. [verified code; app wiring inferred]
- No cycles between types within the slice (Frame → panes → shared helpers; helpers never call up). [verified by the uses table]

### Shallow types / pass-throughs [verified]
- `SpectreReporter.Create` — one-line forward to `new AutoReporter` (public entry, justified as surface).
- `AutoReporter` — chooser + forwarder (42 lines); its forwarding is its job.
- `Header.Bar` (Header.cs:47-48) — private pass-through to `StatusBar.Of`.
- `PaneTitle` — 1 method, 2 lines of logic, used by 4 panes.
- `Palette.Pending => Dim`, `Palette.Ready => Plain` — aliases.
- Count: 3 forwarding members (Create, Header.Bar, AutoReporter.OnEventAsync forward) + 1 single-method class (PaneTitle).

### Grab-bags
- `DisplayText` (75 lines): constants `Between`/`Indent`, Number, Journal, Count, Time, OneLine, StatusText, Duration, Progress, Repeat.
  Mixes number/duration formatting with a status-text rule (OneLine) and a string utility (Repeat). [verified]
- `TaskLine`: path column, line start, time pin, "more" line, message line — documented as "parts the panes share". [verified]

### Size / parameters / flags [verified]
- Types over ~200 lines: `Summary` (240). No method over 40 lines; longest are `Summary.Warnings` (91-120, 30 lines), `Summary.ForALaterRun`
  (126-157, 32), `Display.DrawTimedFrame` (87-115, 29 with nested try). Nesting > 3: `Display.DrawTimedFrame` lock → try → try → catch (4).
- More than 4 params: `WorkingPane.Lines` (6), `WorkingPane.Line` (6), `WaitingPane.Lines` (6), `WaitingPane.Line` (5), `Frame.Build` (5),
  `ProblemsPane.Lines` (5), `StopBanner.Stopping` (5), `Summary.Kept` (5). `width, glyphs` (and often `now`, `column`) are threaded through
  every pane: 9 of 25 files take `Glyphs glyphs` plus `int width` as a pair.
- Bool selecting behaviour: `Tally.Join(..., bool word)` (Tally.cs:22, called with `word: false`/`true` at 10 and 18).

## B. Accretion residue

### Duplicates of core logic [verified]
- `DisplayText.OneLine` (DisplayText.cs:36) is a self-declared copy of core `LineBreaks.OneLine` (LineBreaks.cs:82); remarks say the package
  boundary keeps the core's internal and cite "#98".
- Summary vs `PlainTextLines.Summary` (#60 "same content"): the selection rules are re-implemented side by side, with different wording:
  - Journal-error line chosen by `Outcome is RunOutcome.Unrecorded` — Summary.cs:58 and PlainTextLines.cs:118.
  - Warnings section: guard `WithWarnings.Count == 0`, `WithWarningsInThisRun`, `EarlierSuccessesWithWarnings.Sum(WarningCount)` —
    Summary.cs:93-119 and PlainTextLines.cs:244-266. The earlier-warnings sum is computed in both reporters, not answered by the snapshot.
  - Kept lines + "and N more" — `Summary.Kept` (227-239) and `PlainTextLines.Kept` (269-280).
  - Progress = status text one-lined, then count, joined by ", " — `Summary.Progress` (214-224) + `DisplayText.Progress` (66-71) vs
    `PlainTextLines.Progress` (219-236). The count part differs only in number grouping.
  - "Left for a later run" gated by `Journal is null || Unsucceeded == 0` — Summary.cs:128-140 and PlainTextLines.cs:176-180.
  - Blocked roots list per failure — Summary.cs:200-206 and PlainTextLines.cs:211-215.
- Content differences between the two summaries (against #60 "same content"):
  - Display prints "N tasks were not reached" (`Summary.NotReached`, 70-76, `snapshot.NeverReached`); plain-text summary has no such line
    (grep `NeverReached` in `src/Dagline/*.cs` outside Snapshot.cs: only a doc cref in Runner.cs:70).
  - Plain-text cancelled entries carry settle time, ran duration and progress (`Entry`, 186-195); display's cancelled entries carry path and
    message only (Summary.cs:78-85).
  - Display blocked roots include a group's task count (`Summary.Root`, 210-211); plain text lists paths only.
  - Display's journal-error line includes `error.Message` (Summary.cs:59-60); plain-text summary line does not (it is on the `run ended` line).
- Allowed per-reporter formats (CODING_STANDARDS "smallest surface"): `DisplayText.Duration` (`20m 44s`, whole seconds) vs `DurationText.Of`
  (`1m15s`, tenths); `DisplayText.Count` (grouped `N0`) vs `CountsText.Of` (ungrouped). Recorded as similar-looking, separate by design.
- `ProblemsText` (core) is exception-message formatting; no counterpart here.

### Re-derivation of what the snapshot answers [verified]
- `GroupsPane.Family` (88-113) rebuilds each node's children from `Path.Parent` on every frame; `Snapshot` exposes no children accessor
  (grep: only `this[NodePath]`, `TryGetNode`).
- `Header.Progress` computes percent `Settled*100/Total` (39); `Header.Slots` counts full limits `Limits.Values.Count(IsFull)` (55).
- `ProblemsPane.Title` "blocked behind N failures" uses `snapshot.Blocked.Count` and `Counts[Blocked]` (72-81) — snapshot answers, not derived.
- Not re-derived (read from the snapshot): roll-up and counts (`TaskCounts`, `node.Counts`), `IsWaiting`, `IsEarlierSuccess`, `Working`,
  `Waiting`, `Failed`, `Cancelled`, `NeverReached`, `Blocked`/`TryGetBlocked`, `WarningCount`, `Ran`, `Unsucceeded`. No roll-up is built from
  events (ADR 0010 rule 3 holds).
- Ordering done here (allowed to stay with the reporter): failures/cancelled newest first by `Settled` (ProblemsPane:113-114), waiting by
  `WaitingSince` (WaitingPane:26), working in declaration order.
- `TaskLine.PathColumn` (16-20) measures every task path's cell width on every frame (O(tasks) per frame, 4 per second). [verified code; cost inferred]

### HeardEvents [verified]
- State kept: the last 3 `WarningAdded` events, newest first (HeardEvents.cs:11-23); updated under the lock in `Display.OnEventAsync` (39);
  read by `ProblemsPane` via `Frame.Build`.
- Reason given: "a snapshot does not say when a warning was added". It is not roll-up, so it does not break ADR 0010 rule 3 as worded, but it is
  frame state built from events, and ADR 0012 says a frame depends only on the snapshot and size.
- ADR 0010 consequence: "The snapshot may be ahead of the events a reporter has received". Timer frames read `Source.Current` (Display.cs:100)
  while the warnings come from events, so the Problems title count (`snapshot.WarningCount`) and the listed latest warnings can come from
  different instants. [inferred]

### Closed-set switch sites in the package [verified]
- `NodeStatus` switch: 1 (`StatusMark.For`, StatusMark.cs:29-39, 7 arms + throw). Explicit per-status enumerations: `Tally.Parts`
  (Tally.cs:50-58, all 7 + working/waiting/warnings), `StatusBar.Of` shares (StatusBar.cs:19-28), `Glyphs` record (8 status-ish params,
  plus 2 positional instance lines 37/43), `Palette` (status styles), `SpectreOptions.Ascii` remark (doc list). `NodeStatus.X` references by
  file: Tally 13, StatusBar 9, StatusMark 7, ProblemsPane 4, GroupsPane 3, Summary 3, WorkingPane 2, Header 1, StopBanner 1.
  Adding a status touches ≥ 6 code sites here (Glyphs ×3 lines, Palette, StatusMark, Tally, StatusBar) plus a doc remark.
- `RunOutcome`: 2 (Summary.cs:32-39 switch with wording+style; Summary.cs:58 `is Unrecorded`). Core has `NameText.Of(RunOutcome)` and
  `RunOutcomeExtensions.ToExitCode` as other switch sites.
- Event type: 4 (AutoReporter.cs:20 `is RunStarted`; Display.cs:49 `is RunStarted`; Display.cs:56-64 switch RunStarted/RunEnded;
  HeardEvents.cs:19-23 switch WarningAdded).
- Others: `StopRequester` 1 (StopBanner.cs:48), `FailureKind` 1 (Summary.cs:181), `DisplayMode` 1 (AutoReporter.cs:36).

### Dead code / unused / history comments [verified]
- Every `SpectreOptions` property has a caller: PlainText (tests), Display (sample Batch + tests), Ascii (sample Batch + tests), Console
  (tests), TimeProvider (tests). `DisplayMode` all three values used.
- `SpectreOptions` record equality (`Equals` ×2, `GetHashCode`, `==`, `!=`, `ToString`, `<Clone>$`): 0 callers of equality found in samples/
  tests (grep `SpectreOptions.*==`, `.Equals(`). These 7 of the 26 PublicAPI lines exist because it is a `record`.
- No unused internal members found (each internal type has ≥ 1 caller per the uses table).
- History-narrating comments: 0 (all grep hits are tense in descriptions, e.g. "was cut"). One issue-number reference in a doc remark:
  DisplayText.cs:33 "as #98 decided".

### Public surface (26 lines) [verified]
- `DisplayMode` (4 lines): enum + 3 values, all used.
- `SpectreOptions` (19 lines): class, ctor, 5 props × get/init = 10, plus 7 record-generated members (`<Clone>$`, Equals ×2, GetHashCode,
  ToString, `==`, `!=`).
- `SpectreReporter` (2 lines): class + `Create`.
- Spectre type on public surface: `SpectreOptions.Console : IAnsiConsole?` (used by tests to pass `TestConsole`).

## C. State and side effects

### Can the logic run without console/clock/threads? [verified]
- Frame, panes, Summary, Tally, StatusBar, StyledLine, PaneRows are pure static functions of (snapshot, size, now, glyphs, heard). Testable
  without a console — but `InternalsVisibleTo` is not given to `Dagline.Spectre.Tests` (only core has it), so all 67 tests go through
  `SpectreReporter.Create` with a Spectre `TestConsole` and a fake clock.

### Shared mutable state [verified]
- `Display` fields `_timer`, `_onAlternateScreen`, `_started`, `_abandoned`, `_plainText`, `_timerFailure`, `_heard`: all read and written
  under `lock (_gate)` (System.Threading.Lock) in the three entry points — `OnEventAsync` (31), `DrawTimedFrame` (89, timer thread),
  `Abandon` (148, token callback thread).
- `Terminal._linesDrawn`: only touched from Display under `_gate`.
- `AutoReporter._chosen`: no synchronisation; written on `RunStarted`, read on each event. Relies on ADR 0010 "receives events one at a time".
- Statics: `Glyphs.Unicode/Ascii`, `Palette.*`, `ProblemsPane` kinds, `StopBanner._badge` — immutable.
- Edge [inferred]: `Start` calls `cancellationToken.Register(...)` (Display.cs:70) before `_onAlternateScreen = true` (71). If the token is
  already cancelled, `Register` runs `Abandon` synchronously (Lock is re-entrant), which restores nothing, then the alternate screen is
  entered and the timer started with nothing to restore it. Whether a reporter can receive `RunStarted` with an already-cancelled token was
  not checked in the core.
- Periodic `ITimer` callbacks that fire while the lock is held (e.g. during a slow `RunEnded` print) queue behind it; `_timer is null` guard
  (91) drops them after `StopTimer`. [inferred]

### Error handling vs CODING_STANDARDS endorsed pattern [verified]
- 4 `catch (Exception)` sites, each with a `//` comment: Display.cs:45-48, 102-105, 108-112, 167-171.
- Writes to `IAnsiConsole` are all inside one of these. The plain-text writes in `FallBack` (129-130) and the replayed `RunStarted` (134)
  are not caught on the event path (they propagate so the run drops the reporter, as documented in SpectreReporter remarks 63-65); on the
  timer path they are caught and parked in `_timerFailure`, rethrown on the next event (33).
- `FallBack` asserts with `Debug.Assert` that `PlainTextReporter.OnEventAsync` completes synchronously (135): Display depends on that
  implementation detail of the core reporter.

### Temporal coupling [verified]
- `Display` relies on event order RunStarted → … → RunEnded; `_started` null guards the timer path; events before RunStarted would draw
  nothing (Draw ignores them) but still update `_heard`.
- `Terminal.LeaveAlternateScreen` uses `_linesDrawn` from the last `Draw`; `EnterAlternateScreen` resets it.
- If `Terminal.Print` throws in `End` (83), `FallBack` replays `RunStarted` and the plain-text reporter then prints its whole summary after
  a partly printed display summary. [inferred from code]

## Not covered
- Docs (`docs/articles`) wording against code; Spectre test bodies beyond counting; the core `PlainTextReporter` internals (S-other slice);
  whether the run can deliver `RunStarted` with a cancelled token; performance measurement of per-frame costs.
