# Step 10 and synthesis plan (orchestrator)

## Verified by me (orchestrator reads)
- Loop writes the second checkpoint cell: RunLoop.cs:245 `_checkpoints.Saved(task, save.Text)`; it also picks the refusal exception (RunLoop.cs:235-242). StepCore.cs:171 documents it.
- LineBreaks.OneLine (Dagline/LineBreaks.cs:10) and DisplayText.OneLine (Dagline.Spectre/DisplayText.cs:36) identical bodies.
- `StopRequester.Dagline` read as "journal write failed" at PlainTextLines.cs:131 and StopBanner.cs:48; only producer StepCore.cs:562.
- JournalEntry.cs: format = record parameter names + JsonDerivedType discriminators; remarks state the never-rename policy explicitly; `Cap` fixed by format.
- TaskInstance.StayReady (TaskInstance.cs:117-127) moves Running -> Ready and returns a TaskChange for RollUp.
- Progress overlay twice: SnapshotTaker.cs:157 and Loop/CurrentSnapshot.cs:80.
- Kept limit enforced: TaskSample (via LoopTaskRun.cs:35,53), TaskInstance.cs:193,200,393.
- Empty group earlier success: Continuation.KeepRule (after rule, ADR 0008 "an empty group qualifies") vs NodeSnapshot.IsEarlierSuccess (Counts.EarlierSuccesses > 0, NodeSnapshot.cs:110) answer DIFFERENT questions -> not a bug; at most a doc note.

## Actual vs hindsight (gaps = candidate findings)
Hindsight held up: one loop, one composition root, one fold, one snapshot builder, one catch-all, one run-outcome site, frame/terminal split all exist.
Gaps:
1. No single owner of a task's outcome and per-task state (hindsight: one task-state record + snapshot views). -> F1
2. Reporter presentation: hindsight said selection = snapshot rules, wording per reporter; actual duplicates selection in both reporters, and stop reason is inferred. -> F2
3. Hindsight "indexed compiled graph asked by everyone"; actual: Graph compiles in ctor, 6 sites restate "beneath", ~9 node representations, side arrays by position. -> F3
4. Hindsight "read model depends on graph + rules, never engine"; actual: snapshot types use ProgressSample/TaskInstance/Slots/TaskSamples; progress overlay twice; RollUp driven by public events -> StayReady fake change. -> F4
5. Stop/drain/grace state: ~14 representations; grace stored in core and loop; unlimited checked 4x; pre-cancelled token bypasses Stop guard; ConsoleStop keeps own escalation state. -> F5
6. Journal format implicit + 1 thin fixture (persisted data, highest risk, low frequency). -> F6
7. Options validated at three moments; two defaults twice. -> F7
8. Glossary lacks the ADR 0015 vocabulary; Avoid-term collisions; overloaded "let go"/"hold". -> F8
Tests: T1 no shared approach + QuickJournal rule broken (~186 flushing journals); T2 order-dependent tests on the pool (14 + 14 live); T3 ~30 structure-coupled, ~32 duplicates; T4 unprotected intent (journal compat fixture, flush-before-dependents in a whole run, Spectre and Testing gaps).

Revision to hindsight (constraint the code revealed): ADR 0015 puts progress and the counts beyond the kept on the task's own sample, written off the loop; so the per-task state CANNOT be one record. Target: one loop-owned task record (status, outcome, checkpoint) + the ADR's sample; the kept policy as one type used by both.
Revision 2: Spectre cannot share core internals (public API only), so shared formatting is not achievable without public surface; target moves only SELECTION onto the snapshot and keeps wording per reporter (CODING_STANDARDS).

## Test counts (from 02a-02d)
Dagline.Tests 508 (230 + 278); Spectre 67; Testing.Tests 86; Sample 4 = 665.
Intent 599; structure-coupled 30; duplicates 32; no-value 0; emulator self-tests 4.

## Suspected bugs (separate, mostly inferred)
B1 Spectre Display: token already cancelled at Register -> alt screen entered, never restored (inferred, 04-s7).
B2 TaskHarness: first run's token already cancelled -> planted checkpoint never reaches later runs (inferred, 04-s8 :239,:307).
B3 ConsoleStop escalation ignores an app-initiated drain: first Ctrl+C after app drain drains again (inferred, 08a).
B4 Summary parity (#60 "same content as plain text") broken in 4 places (04-s7).
B5 Two CTS never disposed: HostedDelivery.cs:110, RunLoop.cs:40.
B6 v2 header would be read as v1 header type first (inferred latent, 04-s5).
B7 DaglineException doc claims base of every exception: false.
B8 Spectre header: every Ready task "ready, held", incl. during a drain (inferred).
B9 InstantClock sums concurrent delays; ScriptedClock takes latest (design inconsistency).
Stale docs: Batch README:69 and :36; Basic Program.cs:52; #69/#79 checklists; AGENTS.md "scripted driver"; RunConfigurationException/Runner.Start docs omit reporter wait.
