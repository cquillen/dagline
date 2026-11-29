# 02c: `tests/Dagline.Spectre.Tests`, test by test, and its architecture

Snapshot e400198. All paths are relative to the snapshot root. Every line cited was read.

## How I searched

- `ls tests/Dagline.Spectre.Tests`: 14 test files and 3 helpers (`Screen.cs`, `ScriptedConsole.cs`, `DisplayRun.cs`), plus the csproj.
- `grep -c "\[Test\]"` and `grep -c "\[Arguments("` per file: **67 tests**, 14 `[Arguments]` cases spread over 3 tests (DrawingTests 5, SmallTerminalTests 2+3, SpaceTests 4). [verified]
- I read every file in the project in full (`cat -n`), along with `CODING_STANDARDS.md` §Tests, ADR 0012, `docs/articles/terminal-ui.md`, `src/Dagline.Testing/ScriptedRun.cs`, `src/Dagline.Spectre/AutoReporter.cs`, and `tests/Dagline.TestSupport/PausedBody.cs` and `PausedReporter.cs`.
- `grep -rn InternalsVisibleTo src/Dagline.Spectre tests/Dagline.Spectre.Tests` found nothing. [verified]
- I grepped for reporter wrappers that hold events back (`HeldReporter|PausedReporter|StuckBefore|HandledLines`) across `tests/` and `samples/`.

## Classification

Categories:
- **I** = Intent: pins intended display behaviour through `SpectreReporter.Create` and a real run.
- **S** = Structure-coupled: here this always means the assertion pins whole-frame text far beyond the rule the test names.
- **D** = Duplicate.
- **H** = a self-test of a test helper (Screen). This fits none of the four categories.

No test reaches an internal type of `Dagline.Spectre`. Every product test goes through the public `SpectreReporter`, `SpectreOptions` and `DisplayMode` [verified].

| File | Tests | I | S | D | H | Notes |
|---|---|---|---|---|---|---|
| AsciiTests | 2 | 2 | | | | |
| ChoosingTests | 5 | 5 | | | | Two Auto tests are weaker than they look (see below) |
| DrawingFailureTests | 4 | 4 | | | | |
| DrawingTests | 5 (9 cases) | 5 | | | | |
| GroupsTests | 7 | 6 | 1 | | | |
| HeaderTests | 6 | 6 | | | | |
| ProblemsTests | 7 | 5 | 2 | | | |
| ScreenTests | 4 | | | | 4 | |
| SmallTerminalTests | 3 (5 cases) | 3 | | | | |
| SpaceTests | 4 (7 cases) | 3 | | 1 | | |
| StopBannerTests | 4 | 3 | 1 | | | |
| SummaryTests | 8 | 8 | | | | |
| WidthTests | 1 | 1 | | | | |
| WorkingAndWaitingTests | 7 | 6 | 1 | | | |
| **Total** | **67** | **57** | **5** | **1** | **4** | No-value: 0 |

### Structure-coupled (5) [verified]

Each of these asserts an entire frame with `frame.ShouldBe([...])` when the rule it names lives in one pane:
- `GroupsTests.cs:36-52`: the test is named for the group rows, but it also pins the 3 header lines, the Working pane and the Problems pane.
- `ProblemsTests.cs:31-50`: the test is about failures listed newest first with what each blocks, but it pins the header, all 6 group rows and the Working pane.
- `ProblemsTests.cs:167-182`: the test is about the latest three warnings chosen by event order, but it pins the header, groups and Working pane.
- `StopBannerTests.cs:520-533`: the banner's position under the header is part of the subject, so lines 0-3 earn their place. Lines 4-10 (groups, working) do not.
- `WorkingAndWaitingTests.cs:330-345`: the test is about the working and waiting panes, but it pins the header and groups too. It is near-identical to the example frame in `docs/articles/terminal-ui.md:68-94`.

What this costs: any change to the header's wording or layout, the cap text, or the group-row format breaks these 5 tests in addition to the HeaderTests and GroupsTests that own those rules. That is shotgun surgery inside the suite.

The other frame tests already slice to their subject, so the suite has the technique and these 5 do not use it:
- `frame.Take(3)` for the header.
- `Skip(3).Take(n)` for the groups.
- `Problems(frame)` and `Pane(frame, title)` for the panes.
- A single index such as `frame[3]` for the banner.

### Duplicate (1)

- `SpaceTests.cs:295` (`At_30_rows_the_frame_has_every_pane_cut_to_its_share`) restates the `[Arguments(30, 9, 7, 6)]` case of `SpaceTests.cs:257` on the same `CrowdedRun`. The case asserts the pane line counts and the "and N more …" lines; the separate test adds exact row text for the same height. [verified]
- Partial overlap that I did not count as a duplicate, because each has a distinct setup or subject: "and N more working" is asserted in `WorkingAndWaitingTests.cs:426`, `SpaceTests.cs:280`, `SpaceTests.cs:305` and `SpaceTests.cs:384`. [verified]
- Partial overlap: "the Waiting pane is absent when nobody waits" is asserted in both `SpaceTests.cs:326` and `WorkingAndWaitingTests.cs:523`. [verified]

### Intent tests worth flagging

- **Names promise more than the assertions check:**
  - `GroupsTests.cs:233` "…draws the header alone" asserts only `Frames >= 1` and "Run complete" (238-240). It never checks that the frame is the header alone. [verified]
  - `WorkingAndWaitingTests.cs:509` "…and the working pane not when none is running" asserts that Working (1) is present (522) and never looks at a frame with nothing running. [verified]
- **The Auto tests pass whatever the console accepts:** `ChoosingTests.cs:144` and `:161` (Auto falls back to plain text). `AutoReporter.cs:40` is `!Console.IsOutputRedirected && _console.Profile.Capabilities.Ansi`, and it reads the process's real `Console`. Under a test runner whose output is redirected, both tests give plain text whatever `Ansi` is set to, so they would not catch the ANSI check being removed. [inferred: depends on the runner redirecting stdout]
- **Exact colour codes:** `GroupsTests.cs:205-206` pins the palette's exact 256-colour indexes (`38;5;22` and `38;5;2`). The rule is only that an earlier success is dimmer. This is the only colour assertion in the suite. [verified]
- **A different package's wording:** `ChoosingTests.cs:202` pins the core plain-text reporter's line format (`"2026-11-11T04:13:00Z tasks: 1 running"`) in order to prove that the clock is plumbed through. [verified]
- **A wide single test:** `AsciiTests.cs:11` is one test of about 20 assertions covering every glyph, the header, the banner and the summary. That breadth suits a "no character outside ASCII" property, but one failure hides the rest. [verified]

## Architecture

### Files by display concept [verified]

| File | Concept |
|---|---|
| HeaderTests | header |
| GroupsTests | groups pane |
| WorkingAndWaitingTests | working and waiting panes |
| ProblemsTests | problems pane |
| SpaceTests | sharing lines between the panes |
| StopBannerTests | banner |
| SummaryTests | summary |
| WidthTests | cutting text to the width |
| SmallTerminalTests | below 60×15 |
| DrawingTests | alternate screen, redraw cadence, resize, the frame-fits property |
| AsciiTests | the ASCII glyph set |
| ChoosingTests | display or plain text |
| DrawingFailureTests | fallback when drawing fails |
| ScreenTests | the test emulator |

The files match the sections of `docs/articles/terminal-ui.md` one to one, so finding the test for a rule is easy.

Concepts with no file of their own:
- The fitting rule (ADR 0012 rule 1) is spread over DrawingTests, SmallTerminalTests, WidthTests and SpaceTests.
- Time and duration formatting is spread over Header, Working and Waiting.

### Four competing ways to get a run onto a screen [verified]

1. **`DisplayRun.StartAsync`** (DisplayRun.cs:524-543), used by 54 of 67 tests. It wraps `Dagline.Testing`'s `ScriptedRun` with:
   - a Microsoft `FakeTimeProvider` passed in the options (so `ScriptedRun` does not own the clock, and `ScriptedRun.Advance` is not used);
   - a `TestConsole` with `EmitAnsiSequences`;
   - `DisplayMode.Force`;
   - two private reporter wrappers: `HandledLines` (606-618) and `HeldReporter` (621-638).
2. **A hand-built `ScriptedRun` with its own `FakeTimeProvider`**, in 4 tests: `ChoosingTests.cs:161` and `:186`, `DrawingFailureTests.cs:218` and `:296`.
3. **`Runner.RunAsync` on real threads with the system clock**, in 5 tests: `ChoosingTests.cs:109`, `:126`, `:144` and `DrawingFailureTests.cs:256`, `:278`. Among these, `ChoosingTests.cs:126`, `DrawingFailureTests.cs:256` and `DrawingFailureTests.cs:278` run the display under `DisplayMode.Force` with a real 250 ms timer. Their assertions do not depend on how many frames get drawn.
4. **`Screen.Read`** directly over a console's output, in `ScreenTests` (4 tests) and the DrawingFailureTests.

In addition, 3 tests run a real earlier run first with `Runner.RunAsync` and then continue its journal: `GroupsTests.cs:187`, `HeaderTests.cs:362` and `SummaryTests.cs:46`. Each repeats the same five-line arrangement.

### Overlap between helpers [verified unless marked]

- **Wrappers that hold a reporter back:**
  - `DisplayRun.HeldReporter` (DisplayRun.cs:621);
  - `DrawingFailureTests.StuckBefore` (:335);
  - `ReporterStopTests.HeldReporter` (`tests/Dagline.Tests/ReporterStopTests.cs:139`);
  - `ReporterWaitTests.HeldReporter` (`tests/Dagline.Tests/ReporterWaitTests.cs:384`);
  - `PausedReporter` in `tests/Dagline.TestSupport`.

  That is five variants of one concept. Each keys on `EventLine.Describe`, except `PausedReporter`, which holds back the first event it is handed.
- **A waiting task body** (`BeginWaiting` plus a paused body) is written inline or as a local helper at 8 sites in 3 forms:
  - inline at `AsciiTests.cs:31`, `HeaderTests.cs:262`, `SpaceTests.cs:354`, `SpaceTests.cs:434`, `WidthTests.cs:500` and `WorkingAndWaitingTests.cs:308`;
  - as `GroupsTests.Waiting` (:243);
  - as `WorkingAndWaitingTests.WaitingBody` (:528).

  `tests/Dagline.TestSupport` has `PausedBody` and `StoppedBody` but no waiting body.
- **Helpers that rebuild frame text:**
  - `Pinned` and `Rule` exist in 3 private copies: `ProblemsTests.cs:238/241`, `SpaceTests.cs:395/397` (with the width fixed at 80) and `StopBannerTests.cs:614`, plus `WorkingAndWaitingTests.cs:488 Row`.
  - Other files inline the same thing, e.g. `"── Groups " + new string('─', 50)` at GroupsTests:41, 106, 136, 173, 226 and SmallTerminalTests:473.

  How a pane title rule is drawn is therefore encoded in at least 10 places in the suite.
- **`ScriptedConsole.NextWrite`** (ScriptedConsole.cs:415) exists to wait until the next write has been made. Its one caller (`DrawingFailureTests.cs:316-319`) awaits it with a 30 s real-time `WaitAsync` after `run.Finish(TimeSpan.Zero)`. This is the kind of helper that CODING_STANDARDS §Tests rules out ("no helper exists only to wait until a reporter has handled an event"). I infer the restore happens off the pump once the reporter wait has run out. [inferred]
- **Vestigial async on the helpers:**
  - `DisplayRun.StartAsync` and `EndAsync` return `Task.FromResult` (542, 595), and `DisposeAsync` returns `ValueTask.CompletedTask`.
  - `SpaceTests.CrowdedRun.EndAsync` is `async Task` with no `await` (SpaceTests.cs:225-233). [verified; I did not check whether CS1998 is suppressed]

  These look like leftovers from before `ScriptedRun`. [inferred]
- **Finishing twice:** `SummaryTests.cs:211-213` calls `EndAsync()` and then `Finish()` again in order to read the snapshot.

### Levels, speed, flakiness

- **One level throughout:** every product test is a whole run through the public reporter. That matches the CODING_STANDARDS rule "Frames come from the display… real run whose task bodies are paused". No frame or snapshot is built by hand anywhere (`grep` found no `new Snapshot`/`Frame`). [verified]
- **`Screen`** (374 lines) is a small terminal emulator that understands CUP, EL, ED, SGR, `?1049`, `?25` and `?2026`, measures cell width with Spectre's `CellCount`, and replays resizes. It is the suite's largest helper and has its own 4 tests. It cannot model a terminal that ignores the alternate screen, or where the cursor is left. [verified]
- **No sleeps.** The fake clock moves only on the test thread.
  - `DisplayRun.NextFrame` pumps and then advances (569-574), so the run's own timers (the grace period's) fire inside `Clock.Advance`, and nothing is pumped after them until the next call.
  - `SummaryTests.cs:259` needs a comment to explain why one advance ends the grace period.

  [verified lines; inferred subtlety]
- **`await stop.CancelAsync()` from the test** appears 7 times: Ascii:51, Problems:120, StopBanner:510, 559, 583, Summary:172, 255. `ScriptedRun`'s own docs warn that `CancelAsync` runs its callbacks on the thread pool. The test awaits it before pumping, so it is probably still deterministic, but `Run.Stop()` would stay on the pump. [inferred]
- **Real time and real threads** appear only in the 5 `Runner.RunAsync` tests and in `NextWrite`'s 30 s `WaitAsync`. The real-time limits are 10 s (`DisplayRun._realTimeLimit`, `ChoosingTests`, `DrawingFailureTests:238`), against the 30 s default that CODING_STANDARDS names. [verified]
- **Naming** follows the sentence style of `terminal-ui.md` consistently. Two names claim more than their tests check (see above).

## Display behaviours with no intent test

Sources are ADR 0012 and terminal-ui.md. Marks: [verified] means I grepped or read for it and found nothing; [inferred] means I judged it from the tests I read.

1. **Auto choosing the display on an ANSI terminal whose output is not redirected.** There is no test. It is not reachable through a public seam, because `AutoReporter.cs:40` reads the static `Console.IsOutputRedirected`. [verified]
2. **Plain text by default on standard output as it is when the run starts**, and **the reporter never closing the writer.** [verified: no assertion]
3. **The plain-text fallback being handed the event the display was drawing when it failed, when that event came after `RunStarted`.** DrawingFailure covers only a failure in a timer frame and one in the first write. Also untested: a failure while the summary is being printed. [inferred]
4. **The STOPPING banner's "the journal could not be written" variant.** [verified by grep]
5. **No banner below 60×15.** [verified: SmallTerminal has no drain or stop]
6. **The Problems pane cut naming cancelled tasks and warnings left out** ("1 more cancelled task, 2 more warnings"). Only the failures form is tested. [verified by grep]
7. **The header bar's order of statuses and the dimmer earlier successes in that bar**, and the rule that colours are the same in the frame and the summary. One `StyleAt` assertion exists in the whole suite. [verified]
8. **Durations in hours** ("1h 15m"). [verified by grep]
9. **ADR 0012 rule 2 and the consequences:** putting the cursor below the last frame before leaving the alternate screen, frames still being drawn when the alternate screen is ignored, and every frame repainting every line (stray output overwritten). The emulator cannot show these. [inferred]
10. **A resize to a larger terminal**, which only matters if the run is drawn there afterwards. Only a shrink is tested (`DrawingTests.cs:437`). [verified]
11. **No working pane when nothing is running**, which the name of `WorkingAndWaitingTests.cs:509` promises. [verified]
12. **A graph with no nodes drawing the header alone**, which the name of `GroupsTests.cs:233` promises. [verified]

## Not covered

- I built and ran nothing, so I did not measure speed or confirm flakiness.
- I did not compare against the plain-text summary tests in `tests/Dagline.Tests`, so I cannot say whether the display summary and the plain-text summary are tested twice for the same content.
- I did not read the product sources beyond `AutoReporter.cs`, so I have not checked that every branch has a test.
