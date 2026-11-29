# 08a: Three feature traces, entry point to journal and reporter

Scope: `src/Dagline` (and `src/Dagline.Spectre` for trace 1's last hop). Snapshot e400198.
All paths are relative to `src/Dagline/` unless they start with `Dagline.Spectre/`.

## How I searched
- I read these files in full: `Runner.cs`, `Run.cs`, `Loop/RunLoop.cs`, `Loop/StepCore.cs`, `Loop/Input.cs`, `Loop/Effect.cs`, `Loop/Inbox.cs`,
  `Loop/LoopTaskRun.cs`, `Loop/IRunHost.cs`, `Loop/ThreadPoolHost.cs`, `Loop/HostedDelivery.cs`, `Loop/CheckpointSave.cs`, `Loop/TaskCheckpoints.cs`,
  `Loop/UnmetDependencies.cs`, `TaskOutcome.cs`, `PlainTextReporter.cs`, `ConsoleStop.cs`, `Journal.cs`, `JournalFold.cs`, `Continuation.cs`,
  `BlockedTasks.cs`, and in `Dagline.Spectre/`: `AutoReporter.cs`, `Display.cs`, `ProblemsPane.cs`.
- I read these in part: `TaskInstance.cs` (Settle/Block/SettleWith/Moved/checkpoint members), `TaskContext.cs` (checkpoint members, ctor),
  `JournalFile.cs` (Create/Open/Append/ReadForAppending/ReadWholeLines/Read/WithHeader), `JournalEntry.cs` (TaskSettledEntry, checkpoint entries),
  `PlainTextLines.cs` (lines 1-233), `SnapshotTaker.cs` (Take), `Loop/CurrentSnapshot.cs` (Publish, LayProgressOver), `RunResult.cs` (ctor).
- I grepped for: `4096|_checkpointBytes` (src/), `RunOutcome\.(Incomplete|Stopped|Complete)` (src/), `OperationCanceledException` (src/Dagline),
  `IsUnlimited|DeadlineFrom|GracePeriodRules` (src/Dagline), `CancelLettingCallbackFaultsGo`, and `TryGetBlocked|BlockedTasks`.
- Every hop below is **[verified]**: I read the lines. Anything marked **[inferred]** I did not read.

---

## Trace 1: a task body throws, its requiring dependents block, the operator sees it, outcome Incomplete

### Hops
1. `RunLoop.StartBody` (Loop/RunLoop.cs:302-306) builds a `TaskContext` with `_tasksTokenSource.Token` and hands `RunBodyAsync` to `IRunHost.StartBody`. `ThreadPoolHost.StartBody` (Loop/ThreadPoolHost.cs:19) runs `Task.Run`.
2. `RunLoop.RunBodyAsync` (RunLoop.cs:312-328) awaits `task.Body(context)`. The exception escapes into `catch (Exception escaped)` (l.322-325), "the one catch-all".
3. `TaskOutcome.UnexpectedFailure(escaped)` (TaskOutcome.cs:52-63) runs on the body's thread. It reads Message and StackTrace (consumer code, guarded at l.78-90) and sets `EndedByCancellation` for an OCE. **Conversion: Exception -> TaskOutcome.**
4. `Inbox.Post(Input.BodyEnded(task, outcome))` (RunLoop.cs:327; Input.cs:108; Inbox.cs:23-44) enqueues the input and wakes the loop through `host.RunLoop` (Inbox.cs:96-102). **Conversion: TaskOutcome -> Input (payload boxed as `object`).**
5. `RunLoop.RunAsync` (RunLoop.cs:120-177) takes the input, reads the clock (`IsTimed`), and calls `_core.Apply(input, now)` (l.153).
6. `StepCore.Apply` (Loop/StepCore.cs:209-276) does `BeginStep` and the HasEnded guard, sets `_now`, then dispatches to `BodyEnded` (l.235-236). **Conversion: Input -> TaskOutcome (cast `Input.Outcome`, Input.cs:130).**
7. `StepCore.BodyEnded` (StepCore.cs:371-390):
   - `FreezeSampleOf` (l.397-409) takes the progress and the counts beyond the kept from the sample into the instance.
   - **Decision**: an OCE counts as cancelled only after a stop (`HasStopped ? ended.OnceStopped() : ended`, l.376; TaskOutcome.cs:69).
   - `TaskInstance.Settle` (TaskInstance.cs:144-145). **Decision**: a reported failure wins over the escaped exception. Then `SettleRunning` (l.153-169) ends any open wait. Then `SettleWith` (l.349-361) applies the replacing message and detail. Then `Moved` (l.381-386). **Conversion: TaskOutcome -> IReadOnlyList<TaskChange> (NodeSnapshot + TaskStatusChanged).**
8. `StepCore.Settle` (l.464-473) gives back the slots (`GiveBackTheSlotsOf`, l.475-482). For each change it calls `ApplyAndHold` (l.487-499):
   - `Apply` -> `SnapshotTaker.Record`, `RollUp.TaskChanged`.
   - `Hold` -> `Effect.Publish(event, ChangeSinceLastEvent())`. The change is closed now and its publish is held.
   - Adds `TaskSettledEntry.Of(NodeSnapshot, _now)` (JournalEntry.cs:97-108). **Conversion: NodeSnapshot -> TaskSettledEntry.**
9. **Decision: the blocked cascade.** `InstanceOf(task).Status is Failed` leads to `Block` (StepCore.cs:384-387, 506-516).
   - `UnmetDependencies.Failed` (Loop/UnmetDependencies.cs:84-101) does a BFS over `_dependentsOf`, `Requires` only, through the groups (`Reach`, l.104-120). The result is sorted into declaration order.
   - Each blocked task: `TaskInstance.Block(failed.Path, _now)` (TaskInstance.cs:130), then `TaskOutcome.Blocked(NodePath)`, then `ApplyAndHold` into the **same `_entries` list**, then `_settling.Add`.
   - Every blocked settle uses the same `_now` (ADR 0003 "same instant": verified).
10. `Record(_entries, JournalFlush.ToDisk, AfterWrite.Settles)` (StepCore.cs:389, 889-899) appends `Effect.Record` as the last effect and sets `_afterWrite`. **Conversion: List<JournalEntry> -> Effect.**
11. `RunLoop.CarryOut` (RunLoop.cs:181-224), case Record, calls `Write` (l.249-260), which calls `JournalFile.Append(entries, flush)` (JournalFile.cs:136-153).
    - Every entry is serialized into one MemoryStream, then there is one `Write` and one `Flush(flushToDisk:true)`. ADR 0009 "entries written together share one flush": verified.
    - **Decision (second half)**: whether to flush at all is `flush is ToDisk && FlushesToDisk` (l.146). The core picks ToDisk/None and the file applies the durability.
    - **Conversion: JournalEntry -> JSON bytes.**
12. `Write` returns `Input.Written(null)`, or `Input.Written(cause)` when `FileSystemFailure.Is` (RunLoop.cs:256-259). **Conversion: success/Exception -> Input.** The inner `while (written is {} result)` (l.154-157) feeds it straight back to `_core.Apply(result, default)`. It never enters the inbox.
13. `StepCore.Apply` sees that `_afterWrite` is set and calls `Written` (l.902-935), then `Continue(Settles)`, then `AfterTheSettlesAreWritten` (l.523-541):
    - `PublishHeld` releases the held effects, in this order: WaitingChanged (if any), TaskStatusChanged(Failed), then TaskStatusChanged(Blocked) for each blocked task.
    - `UnmetDependencies.Settled` runs for each settled task, then for each group from `RollUp.TakeSettled`. A `Meets(kind)` check makes `after` dependents of the failed task and of the blocked tasks count as met.
    - `MakeReady` (l.681-698) publishes TaskStatusChanged(Ready).
    - `AnnounceSettledGroups` (GroupSettled).
    - `StartWhatFits` (l.558-624).
14. Back in `CarryOut`, for each Publish effect: `_core.SnapshotAfter(change)` (StepCore.cs:282, which is `SnapshotTaker.Take`, SnapshotTaker.cs:110-146), then `RunLoop.Publish` (RunLoop.cs:282-287), then `CurrentSnapshot.Publish` (CurrentSnapshot.cs:77-78), then `HostedDelivery.Publish` (HostedDelivery.cs:37-43).
    - **Conversions: SnapshotChange -> Snapshot; (RunEvent, Snapshot) -> queued tuple.**
    - Only the last publish of the list carries `_core.Sampled` (`LastPublishIn`, RunLoop.cs:264-276).
15. `HostedReporter.Publish` (HostedDelivery.cs:125-144) enqueues the tuple under its lock and schedules `host.DeliverToReporter(DeliverAsync)`. `DeliverAsync` (l.163-179) then awaits `reporter.OnEventAsync(event, snapshot, _dropped.Token)`.
16. Plain text: `PlainTextReporter.OnEventAsync` (PlainTextReporter.cs:142-163) calls `Handle` (l.165-193).
    - For TaskStatusChanged{Failed}, `PlainTextLines.About` (PlainTextLines.cs:33-37) prints the `failed <path> in <d> (unexpected failure): <msg>` line plus the kept detail.
    - For each TaskStatusChanged{Blocked}, `Handle` gathers consecutive events with the same `BlockedBy` into a `BlockedStreak` (l.174-185) and prints nothing yet.
    - The streak becomes one line, `blocked N tasks by <cause>` (`PlainTextLines.Blocked`, l.61-62), only when the next non-matching event arrives (`TakeBlockedLine`, l.209-218), or when the idle line fires.
    - **Conversion: N events -> 1 line.**
17. Spectre: `AutoReporter.OnEventAsync` (Dagline.Spectre/AutoReporter.cs:15-26) forwards to `Display.OnEventAsync` (Display.cs:26-52).
    - For a TaskStatusChanged it only updates `_heard` (l.39). `Draw` (l.54-65) acts on RunStarted and RunEnded only.
    - The problems pane is drawn by the 250 ms timer: `DrawTimedFrame` (l.87-115) calls `DrawFrame(started.Source.Current)` (l.117), then `Frame.Build`, then `ProblemsPane.Lines` (ProblemsPane.cs:25-57).
    - `Title` (l.63-82) shows "N tasks blocked behind M failures", from `snapshot.Counts[Blocked]` and `snapshot.Blocked.Count`. `Failures` (l.84-99) shows "blocks N" per failed task, via `snapshot.TryGetBlocked`.
    - Those come from `BlockedTasks.Among` (BlockedTasks.cs:43-73), which regroups the snapshot's nodes by `BlockedBy` and computes the roots, lazily per snapshot (Snapshot.cs:214-215, 282-283).
    - **Conversions: Snapshot -> BlockedTasks -> StyledLine.**
18. The run ends. `StartWhatFits`, once nothing is left to start and nothing is running, calls `EndIfDone` (StepCore.cs:710-722).
    - **Decision**: `Complete` if succeeded == all tasks, `Stopped` if ending early, otherwise `Incomplete`. `_milestones` gets `Ended` and `Outcome` (Unrecorded if a write failed).
    - `Record([RunEndedEntry], ToDisk, End)`.
    - `Written` -> `AfterTheEndIsWritten` (l.729-738) emits CloseJournal, Publish(RunEnded), EndRun.
    - `RunLoop.End` (RunLoop.cs:411-420) lets go of the token and the timer and calls `_delivery.Complete`. Then comes the reporter-wait timer, then the `ReportersDone` input. `RunAsync` breaks and builds `RunResult(Source.Current.Outcome!.Value, ...)` (l.163).
    - **Conversion: RunMilestones.Outcome -> RunEndedEntry.Outcome, RunEnded.Outcome, Snapshot.Outcome and RunResult.Outcome (four copies of one value).**

### Counts
- **Layers crossed: 14.** In order: RunLoop (body runner) -> TaskOutcome -> Input/Inbox -> RunLoop (turn) -> StepCore -> TaskInstance -> UnmetDependencies -> SnapshotTaker/RollUp -> JournalEntry -> JournalFile -> CurrentSnapshot -> HostedDelivery/HostedReporter -> IReporter (PlainTextReporter/PlainTextLines | AutoReporter/Display/Frame/ProblemsPane) -> Snapshot/BlockedTasks.
- **Conversions: 12.**
  1. Exception -> TaskOutcome
  2. TaskOutcome -> Input
  3. Input -> TaskOutcome
  4. TaskOutcome -> TaskChange list
  5. TaskChange -> NodeSnapshot -> TaskSettledEntry
  6. entries -> Effect.Record
  7. JournalEntry -> JSON bytes
  8. write result -> Input.Written
  9. event -> Effect.Publish(event, SnapshotChange)
  10. SnapshotChange -> Snapshot
  11. (event, snapshot) -> reporter queue tuple
  12. events/Snapshot -> text lines / BlockedTasks -> StyledLine
- **Decisions and where they are made:**
  - Exception classification: TaskOutcome.cs:52-63, on the body thread.
  - Cancellation only after a stop: StepCore.cs:376.
  - A reported failure wins: TaskInstance.cs:145.
  - The blocked set: UnmetDependencies.cs:84-101.
  - One flush for all the entries: StepCore.cs:382-389.
  - Flush or not by durability: JournalFile.cs:146.
  - The held-publish ordering: StepCore.cs:487-499, 523-541.
  - The outcome rule: StepCore.cs:717-720.
  - Which publish carries the sampled positions: RunLoop.cs:264-276.
- **Hops that add nothing:**
  - `HostedDelivery.Publish` (a pure fan-out loop).
  - `AutoReporter.OnEventAsync` (forwards to the reporter it chose).
  - `RunLoop.Publish` (two calls plus clearing a flag).

### Surprises
- **[verified]** The core publishes the cascade as N separate TaskStatusChanged(Blocked) events. Two consumers then rebuild "the cascade" each in its own way:
  - PlainTextReporter groups **consecutive** events with the same cause into one line (PlainTextReporter.cs:174-185).
  - `BlockedTasks.Among` groups **snapshot nodes** by cause and computes the roots (BlockedTasks.cs:43-73). The Spectre pane and summary and the plain-text summary read it.

  Two groupings of one fact. The core's `_blocked` list (StepCore.cs:80) holds the cascade as a unit and throws it away.
- **[verified]** The Spectre Display ignores the snapshot that arrives with a failure event. It redraws from `Source.Current` on a 250 ms timer (Display.cs:74, 100), so the failure appears up to 250 ms later, from a newer snapshot. Only RunStarted and RunEnded use the snapshot that comes with the event.
- **[verified]** The flush decision is split. StepCore picks `ToDisk` or `None` per record, and JournalFile vetoes `ToDisk` under `HandedToOperatingSystem` (JournalFile.cs:146). The core cannot see the durability.
- **[verified]** Classifying an exception as a cancellation (`EndedByCancellation`) happens at the catch site. Whether that cancellation counts is decided in the core. That split is deliberate (the body thread reads the consumer's exception once), and it is correct.
- **[verified]** The run's outcome is copied four ways (milestones, RunEndedEntry, RunEnded, RunResult). `RunResult.Outcome` is read back from `Source.Current.Outcome` (RunLoop.cs:162-163), not from the EndRun effect.
- **[verified]** Progress is laid over a snapshot in two places: `SnapshotTaker.LayProgressOver` for the snapshot an event carries, and `CurrentSnapshot.LayProgressOver` (CurrentSnapshot.cs:80-99) for reads of the current snapshot.

---

## Trace 2: a checkpoint save on a new journal, then a continuing run hands it back

### Hops (run 1: a new journal)
1. `Run.Start` (Run.cs:113-127): `RunSettings.From` validates, then `options.Journal.Open(clock)` (Journal.cs:122), then `NewJournal.Open` (l.158-162), then `JournalFile.Create` (JournalFile.cs:67-81).
   - Create runs: `CreateDirectory`, then `TryClaimNew` (lock and file), then `WithHeader` (l.237-255).
   - `WithHeader` builds an empty `JournalFold.Of(header, [])`, appends the header with ToDisk, and flushes the directory entries.
2. The `RunLoop` ctor (RunLoop.cs:63-81) builds the `StepCore` ctor (StepCore.cs:117-156).
   - For each task: `new TaskInstance(task, journal?.CheckpointAt(task.Path) ?? "")` (l.139). On a new journal that gives "".
   - Then `TaskCheckpoints(graph, _core.CheckpointOf)` (TaskCheckpoints.cs:14-21) **copies** each checkpoint into a cell array.
3. In the body: `TaskContext.SaveCheckpointAsync(text)` (TaskContext.cs:434-445). It null-checks, then **makes the size decision**: `UTF8.GetByteCount(text) > 4096` throws `ArgumentException` synchronously (l.437-442). It counts the bytes twice when the save is too big. The limit is defined only here (grep `4096|_checkpointBytes`: 3 hits, all in TaskContext.cs).
4. `TaskContext.ChangeCheckpoint` (l.463-471) handles the token: a cancelled token gives `Task.FromCanceled`.
5. `LoopTaskRun.SaveCheckpointAsync` (Loop/LoopTaskRun.cs:86) forwards to `Inbox.PostSave` (Inbox.cs:52-57). PostSave builds `new CheckpointSave(text, host.CompletionOptions)` (CheckpointSave.cs:10-35), posts `Input.SaveCheckpoint`, and returns `save.Answered`. **Conversion: string -> CheckpointSave (holding a TCS) -> Input.**
6. `RunLoop.RunAsync` sets `_lastSave = input.Save` (RunLoop.cs:134-137), so that a fault can answer the save. Then it calls `_core.Apply`.
7. `StepCore.Apply`: **a decision**. A save is applied even after the end (l.221).
8. `StepCore.SaveCheckpoint` (StepCore.cs:746-769) makes four decisions in order:
   - not running: `SaveRefused` (`TaskInstance.CheckpointChangeRefusal`, TaskInstance.cs:314-316);
   - an earlier write failure: `SaveNotWritten`;
   - no change (clearing nothing): `SaveMade` at once (`IsCheckpointChangedBy`, l.322);
   - otherwise `_saving = (task, save)`, then `Record([CheckpointSavedEntry], ToDisk, Save)` (`EntryOf`, l.771-774). **Conversion: string -> CheckpointSavedEntry or CheckpointClearedEntry.**

   With no journal, `Record` calls `Continue(Save)` directly (l.891-898).
9. `RunLoop.CarryOut` (Record) -> `Write` -> `JournalFile.Append` -> flush to disk -> `Input.Written(null)`. This is the same machinery as trace 1, hops 11-12.
10. `StepCore.Written` -> `Continue(Save)` -> `AfterTheSaveIsWritten` (l.776-782). It calls `TaskInstance.ChangeCheckpoint(text)` (TaskInstance.cs:329) and emits `Effect.SaveMade(task, save)`. On a failed write, `SaveNotRecorded` (l.788-793) runs, then `StartWhatFits`, which applies `Stop(Dagline)`.
11. `RunLoop.CarryOut` (AnswerSave) -> `RunLoop.AnswerSave` (RunLoop.cs:231-247) branches three ways:
    - a refusal: `save.Refuse(refusal)`;
    - not written: `save.Refuse(new JournalWriteException(notWritten, Source.Current))`;
    - made: `_checkpoints.Saved(task, text)` (a `Volatile.Write`, TaskCheckpoints.cs:27), then `save.Made()` (`TrySetResult`).

    ADR 0015 "a checkpoint save completes when its entry is on disk": verified. `Made` follows the Append, which flushed.
12. The body resumes; ThreadPoolHost uses `RunContinuationsAsynchronously`. `TaskContext.Checkpoint` (TaskContext.cs:390) -> `LoopTaskRun.CheckpointOf` (LoopTaskRun.cs:79) -> `TaskCheckpoints[task]` (a `Volatile.Read`, TaskCheckpoints.cs:24) returns the new text.

### Hops (run 2: `Journal.Continue`)
13. `Journal.Continue(dir, id)` (Journal.cs:113-119) validates its arguments and returns `ContinuedJournal(JournalLocation.Of(dir,id), durability)`. Nothing is opened yet.
14. `Run.Start` -> `ContinuedJournal.Open` (Journal.cs:164-168) -> `JournalFile.Open` (JournalFile.cs:92-99):
    - `location.ThrowIfNotFound()` runs before the lock, so a missing journal leaves no lock file behind.
    - `ClaimExisting` (l.261-280) calls `JournalLock.Claim` (JournalLock.cs:32): the lock file opened with `FileShare.None`. Then it opens a FileStream ReadWrite.
    - `OwningOnSuccess` (l.312-329) disposes the lock if the read fails.
15. `ReadForAppending` (JournalFile.cs:288-306) reads every byte. `ReadWholeLines` (l.339-344) **trims** to the last LF, which drops a torn last line. `Read` (l.346-359) checks the header and the version, then calls `Entries`, then `ReadEntry` (l.369-385). `stream.SetLength(wholeLength)` truncates the torn tail on disk. Then it seeks to the end. **Conversion: bytes -> JSON lines -> JournalEntry stream.**
16. `JournalFold.Of` (JournalFold.cs:84-93) calls `Add` (l.113-149):
    - `CheckpointSavedEntry` sets `_checkpoints[path]`.
    - `CheckpointClearedEntry` removes it.
    - `TaskSettledEntry` with Succeeded **removes the checkpoint** (l.129-132) and updates `_latestSettles`.

    **Conversion: JournalEntry stream -> JournalFold.**
17. The `StepCore` ctor -> `new Continuation(graph, fold)` (Continuation.cs:24-54):
    - `fold.EarlierSuccessAt` (JournalFold.cs:102-105) gives "latest settle succeeded and not set aside".
    - `KeepRule.Keeps` (Continuation.cs:88-106) applies the `after` rule. A task that fails it is `SetAside`.
18. In the `StepCore` ctor (StepCore.cs:137-139), each task becomes either `TaskInstance.EarlierSuccess(task, recorded)` (TaskInstance.cs:61-71, no checkpoint) or `new TaskInstance(task, fold.CheckpointAt(path))` (JournalFold.cs:111). **Conversion: JournalFold -> TaskInstance.Checkpoint.**
19. `TaskCheckpoints` copies them again (hop 2). In the second run's body, `TaskContext.Checkpoint` -> `LoopTaskRun.CheckpointOf` -> `TaskCheckpoints[task]` returns the text from run 1.

### Counts
- **Layers crossed, save: 9.** TaskContext -> LoopTaskRun -> Inbox/CheckpointSave -> RunLoop -> StepCore -> TaskInstance -> JournalEntry -> JournalFile -> RunLoop.AnswerSave/TaskCheckpoints.
- **Layers crossed, continue: 8.** Journal -> ContinuedJournal -> JournalFile -> JournalLock -> JournalFold -> Continuation -> StepCore/TaskInstance -> TaskCheckpoints -> TaskContext.
- **Conversions: 8.**
  1. string -> CheckpointSave
  2. CheckpointSave -> Input
  3. string -> Checkpoint{Saved|Cleared}Entry
  4. entry -> bytes
  5. write result -> Input.Written
  6. Effect(AnswerSave: Refusal/JournalError) -> Exception or a TCS result
  7. bytes -> JournalEntry -> JournalFold
  8. JournalFold -> TaskInstance.Checkpoint -> TaskCheckpoints cell
- **Decisions and where they are made:**
  - The size limit: TaskContext.cs:437, outside the core, synchronous.
  - Token already cancelled: TaskContext.cs:465.
  - Running or refused: TaskInstance.cs:314.
  - Write failed earlier: StepCore.cs:755.
  - No-op clear: TaskInstance.cs:322 / StepCore.cs:761.
  - Saved or cleared entry kind: StepCore.cs:771-774.
  - Which exception the refusal carries (`JournalWriteException` wrapping): RunLoop.cs:242-245, a decision made in the loop.
  - The torn-line trim: JournalFile.cs:341, 298.
  - A checkpoint dropped on success: JournalFold.cs:129-132.
  - Earlier success or set aside: JournalFold.cs:103 plus Continuation.cs:40-47.
- **Hops that add nothing:**
  - `LoopTaskRun.SaveCheckpointAsync` (=> `inbox.PostSave`).
  - `LoopTaskRun.CheckpointOf` (=> `checkpoints[task]`).
  - `TaskContext.ChangeCheckpoint`, apart from the token check.
  - `Journal.Continue` -> `ContinuedJournal.Open` -> `JournalFile.Open`: two thin hops. The private subclasses exist to defer opening.
  - `CheckpointSave.Made` / `Refuse` (wrappers around a TCS).

### Surprises
- **[verified]** A task's checkpoint lives in **two cells**:
  - `TaskInstance.Checkpoint`, which the core owns and reads for `IsCheckpointChangedBy`;
  - `TaskCheckpoints._texts`, which **the loop writes** in `AnswerSave` (RunLoop.cs:245) and body threads read.

  They are seeded separately: TaskCheckpoints copies from `_core.CheckpointOf` at construction (RunLoop.cs:76). They are kept in step by two writes: core l.780, then loop l.245. This is state changed outside the core. The loop is documented to "decide nothing" (RunLoop.cs:8, "deciding nothing"), yet it chooses the refusal exception type and writes the cell.
- **[verified]** The 4 KB limit is checked only at the TaskContext call. Neither the core nor the journal read checks it, so a journal with a longer `CheckpointSavedEntry` would be accepted [inferred: I found no other check, from the 4096 grep]. The limit is a private const of TaskContext, not part of `LimitSizes` or the journal format.
- **[verified]** The loop keeps `_lastSave` (RunLoop.cs:49, 134-137) only to answer a save on a fault. It is a second piece of save-tracking beside the core's `_saving` (StepCore.cs:94).
- **[verified]** The rule "a checkpoint is dropped when the task succeeds" lives only in the read fold (JournalFold.cs:129-132). In the run that succeeds, `TaskInstance.Checkpoint` is not cleared. That does not matter, because a settled task refuses saves.

---

## Trace 3: Ctrl+C drain, then SIGTERM stop, then the grace end, outcome Stopped

### Hops: the drain
1. `ConsoleStop.Hook(run)` (ConsoleStop.cs:76-86) subscribes `Console.CancelKeyPress` (behind an RS0030 suppression) and `PosixSignalRegistration.Create(SIGTERM)` (l.110-120; null when the platform does not support it).
2. Ctrl+C: `OnCancelKeyPress` (l.170-176) -> `CtrlCPressed` (l.129-149), under ConsoleStop's own `_gate`.
   - **Decision**: the first press drains (`_run.Drain()`); any later press calls `StopTheRun`.
   - `pressed.Cancel = true` keeps the process alive.
3. `Run.Drain` (Run.cs:76) -> `RunLoop.Drain` (RunLoop.cs:115) -> `Inbox.Post(Input.Drain)`. **Two forwarding hops.**
4. `RunAsync` -> `StepCore.Apply` -> `Drain` (StepCore.cs:799-808).
   - **Decision**: only from `Life.Running`, which `LifeNow` derives from the milestones (l.179-185).
   - `ApplyDrain` (l.810-814) sets `_milestones.Drain` and publishes `DrainRequested`.
   - Then `EndIfDone`, which does nothing while tasks run.
5. The publish runs as in trace 1, hops 14-16. `PlainTextLines.About` prints `drain requested: letting N running finish` (PlainTextLines.cs:41).

### Hops: the stop (SIGTERM path)
6. `OnTerminate` (ConsoleStop.cs:178-184) -> `SigtermReceived` (l.153-165) -> `StopTheRun` (l.186-190). It sets `_stopped = true`, so ConsoleStop stops listening: a later Ctrl+C is not cancelled and goes to the OS. Then `_run.Stop()`.
7. `Run.Stop` (Run.cs:88) -> `RunLoop.Stop(StopRequester.App)` (RunLoop.cs:118) -> `Inbox.Post(Input.Stop(App))`.

### Hops: the stop (token path)
8. `Runner.Start(graph, options, token)` (Runner.cs:143-144) -> `Run.Start(..., ThreadPoolHost.Instance, token)` (Run.cs:113-127) -> `RunLoop.Start(token)` (RunLoop.cs:100-112). There are two branches:
   - a token **already cancelled** posts `Input.StartStopped` (`Input(Start, Payload: StopRequester.App)`, Input.cs:104);
   - otherwise `token.UnsafeRegister(loop => loop.Stop(StopRequester.App))` (l.108).
9. **Where the paths converge:**
   - The live-token callback and `Run.Stop` both call `RunLoop.Stop(App)`, so both become `Input.Stop(App)` (RunLoop.cs:118).
   - The already-cancelled token does not converge there. It travels inside the Start input. The core consumes it in `AfterTheRunStartIsWritten`, which calls `ApplyStop(StopRequester.App)` directly (StepCore.cs:359-362) and bypasses `Stop`'s guard.
   - ADR 0016 "whichever comes first applies the stop, the other changes nothing" is decided in `StepCore.Stop`'s guard `LifeNow is not (Running or Draining) => return` (l.823-826).
10. `StepCore.Stop` (l.821-836) calls `ApplyStop` (l.843-856):
    - It sets `_milestones.Stop = new StopState(now, grace, GracePeriodRules.DeadlineFrom(...), by)`.
    - It emits `Effect.SignalTheTasks`.
    - **Decision**: it emits `Effect.StartGracePeriod` only if something is running and the grace period is limited and above zero (l.850).
    - It publishes `StopRequested`.
    - Back in `Stop`: a zero grace period with tasks running goes straight to `LetGo()`; otherwise `EndIfDone`.
11. `RunLoop.CarryOut`:
    - `SignalTheTasks` -> `_host.Signal(_tasksTokenSource)` (RunLoop.cs:205-206) -> `ThreadPoolHost.Signal` -> `CancelLettingCallbackFaultsGo` (ThreadPoolHost.cs:23). Each body's `TaskContext.CancellationToken` is that token (RunLoop.cs:304).
    - `StartGracePeriod` -> `StartTimer(_gracePeriod, Input.GracePeriodOver)` (RunLoop.cs:334, 341-359). It **checks `ClockWaitRules.IsUnlimited` again** (l.343), then calls `_clock.CreateTimer(_ => Inbox.Post(over))`. A clock that refuses posts `over` at once, carrying the refusal.
    - Publish StopRequested -> `PlainTextLines.Requested` (PlainTextLines.cs:126-138) prints `stop requested: waiting up to <grace> for N running`.
12. During the wait, bodies that end are applied through `BodyEnded`. With `HasStopped`, an OCE becomes Cancelled (`OnceStopped`). Each settle is recorded and flushed. In `AfterTheSettlesAreWritten`, `StartWhatFits` sees `IsEndingEarly`, so `EndIfDone` runs and starts nothing.

### Hops: the grace end
13. The timer fires on the clock's thread: `Inbox.Post(Input.GracePeriodOver)`. Then `StepCore.Apply` (l.268-269) -> `LetGo` (l.863-882):
    - If nothing is running, it returns.
    - Otherwise it publishes `GraceEnded`. Then, for each task in declaration order that is Running: `FreezeSampleOf`, then `Settle(task, TaskInstance.LeaveBehind(now))` (TaskInstance.cs:151, `TaskOutcome.LeftBehind` = Cancelled with the replacing message). Then `Record(_entries, ToDisk, Settles)`.
14. `Write` -> `Written` -> `AfterTheSettlesAreWritten` publishes the held TaskStatusChanged(Cancelled) events. `after` dependents may become ready and stay ready. `StartWhatFits` -> `EndIfDone`.
    - **Decision**: the outcome is `Stopped` because `IsEndingEarly` and not every task succeeded (l.717-719).
    - Then `Record(RunEndedEntry)` -> `AfterTheEndIsWritten` -> CloseJournal -> Publish(RunEnded) -> EndRun.
15. `RunLoop.End` (l.411-420): `LetGoOfTheTokenAndTheTimer` unregisters the app token and disposes the grace timer. `_delivery.Complete(() => Post(ReportersDone))`. If any reporter is busy, `StartTimer(_reporterWait, ReporterWaitOver)`.
    - `ReporterWaitOver` goes to `_delivery.DropTheBusy` (RunLoop.cs:145-150; HostedDelivery.cs:73-79, 213-227).
    - Then `ReportersDone` breaks the loop, and `RunResult(Source.Current.Outcome = Stopped, ...)` is built (RunLoop.cs:160-163).
16. A body still running after the let-go that later ends posts BodyEnded. `TaskInstance.Settle` returns `[]` because the task is not running (TaskInstance.cs:155-158), so `BodyEnded` returns with no effects. After the end, `Apply`'s HasEnded guard drops the input (StepCore.cs:221-224).

### Counts
- **Layers crossed: 10.** ConsoleStop -> Run -> RunLoop -> Inbox -> StepCore (Life/milestones) -> IRunHost (Signal) -> TimeProvider timer -> TaskInstance -> JournalFile -> HostedDelivery/PlainTextReporter -> RunResult.
- **Conversions: 7.**
  1. console/POSIX signal -> Drain()/Stop()
  2. CancellationToken -> `Input.StartStopped` or a registration -> `Input.Stop(App)`
  3. Input -> `RunMilestones.Drain/Stop` (DrainState/StopState)
  4. timer callback -> `Input.GracePeriodOver` (possibly carrying a refusal)
  5. running instance -> `TaskOutcome.LeftBehind` -> TaskChange -> TaskSettledEntry
  6. milestones -> RunOutcome
  7. snapshot outcome -> RunResult
- **Decisions and where they are made:**
  - First press drains, then stop, then the OS: ConsoleStop.cs:138-145, 168, outside the core and under its own lock.
  - A token already cancelled: RunLoop.cs:102-103, in the loop, carried in the Start payload.
  - A drain only while Running: StepCore.cs:801.
  - A stop only while Running or Draining: StepCore.cs:823.
  - Whether a grace timer is needed: StepCore.cs:850. Unlimited checked again at RunLoop.cs:343.
  - Zero grace lets go at once: StepCore.cs:829.
  - An OCE is cancelled after a stop: StepCore.cs:376.
  - Let go in declaration order: StepCore.cs:872.
  - Outcome Stopped: StepCore.cs:718.
- **Hops that add nothing:**
  - `Run.Drain` -> `RunLoop.Drain`, and `Run.Stop` -> `RunLoop.Stop`. Each is one-line forwarding, so each request crosses Run -> RunLoop -> Inbox.
  - `Runner.Start` -> `Run.Start`, which only supplies the default host.
  - `GracePeriodRules.IsUnlimited` -> `ClockWaitRules.IsUnlimited` (an alias, GracePeriodRules.cs:12).
  - `RunLoop.StartGracePeriod` (a one-line wrapper over StartTimer).

### Surprises
- **[verified]** The stop is applied from three call sites in the core:
  - `Stop` (with the guard, the zero-grace let-go, and EndIfDone);
  - `AfterTheRunStartIsWritten` (`ApplyStop` directly, for the token already cancelled);
  - `StartWhatFits` on a write failure (`Stop(StopRequester.Dagline)`, l.560-563).

  All three are inside the core. The already-cancelled token converges with the other two only at `ApplyStop`, not at `Input.Stop`: it travels as a Start payload, which the loop chose at RunLoop.cs:102-103.
- **[verified]** The "unlimited grace period" rule is checked in two places. The core decides whether to emit StartGracePeriod (StepCore.cs:850). The loop's `StartTimer` checks `IsUnlimited` again (RunLoop.cs:343), because the reporter wait shares that helper. It is harmless, but it is one rule tested on both sides of the seam.
- **[verified]** The drain-then-stop escalation and the "after a stop, let the OS have the next Ctrl+C" policy live in ConsoleStop, with state of its own (`_presses`, `_stopped`). ConsoleStop does not read the run's life. If the run drains for another reason (`Run.Drain` from app code), the first Ctrl+C still sends a Drain, which the core ignores, so it takes a second press to stop. **[inferred from the code paths; not tested]**
- **[verified]** The app token's registration is let go in `RunLoop.End`, and the grace timer is disposed there too: state outside the core that the core's EndRun effect implies.

---

## Cross-trace observations
- **[verified]** The record -> Written -> continue machinery (StepCore.cs:889-957, RunLoop.cs:153-157, 249-260) serves all three traces the same way. `AfterWrite` has 5 cases.
- **[verified]** Every public request (Drain, Stop, a token cancel, a body's end, a save, a timer) reaches the core only as an `Input` through `Inbox.Post`. I found no state change of the core outside `StepCore.Apply`. The exceptions are the loop-owned pieces: the `TaskCheckpoints` cell, `_lastSave`, `_currentIsOutOfDate`, `_journalError`, the timers and the token registration.
- **[verified]** Decisions taken outside the core in these traces:
  - the checkpoint size (TaskContext);
  - exception classification (TaskOutcome on the body thread);
  - durability (JournalFile);
  - torn-line trim and checkpoint-on-success (journal read and fold);
  - earlier success and set-aside (Continuation, which the core builds);
  - which refusal exception a failed save gets (RunLoop.AnswerSave);
  - which publish carries the sampled positions (RunLoop.LastPublishIn);
  - Ctrl+C escalation (ConsoleStop);
  - grouping the blocked cascade (PlainTextReporter, BlockedTasks).

## Not covered
- `RollUp` (group status and counts), `SnapshotTaker.Close`, `HeldTasks` and `Slots` internals. I read only the call sites.
- `Frame.Build` and the other Spectre panes. `Dagline.Spectre/Summary.cs` I only grepped.
- The scripted host in `Dagline.Testing` (another `IRunHost`), and `WatchedFileStream` / `Journal.WithWatchedFile` (the test seam).
- Whether a test covers ConsoleStop after a drain the app requested (the surprise noted under trace 3).
