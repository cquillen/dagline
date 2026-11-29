# A stop starts nothing new, *after* tasks included

When a run is asked to stop, nothing new starts from that moment and every running task has its cancellation signalled. That includes *after* tasks, even though *after* reads like `finally` and a reader would expect cleanup to run on the way out.

The reason is that an operator who asks for a stop wants the process back in seconds, and an *after* task is a full task that may take minutes or wait on an external system. Most of them could not run anyway: tasks a stopped run never reached are not settled, so an *after* dependency on a group with unreached members is never met. Running only those whose upstreams happened to have settled would make cleanup depend on timing. Cleanup that must happen before the process exits belongs in the task's own code. Everything else happens in a later run that continues the journal.

A drain starts nothing new in the same way, *after* tasks included, though it does not signal the running tasks (see ADR 0014). The second reason holds for it as much as for a stop.

After a stop the run waits a grace period, 30 seconds by default, for its running tasks to end. Only the grace period running out ends the wait (see ADR 0014). Dagline cannot kill a task, so a task still running when the wait ends is recorded as cancelled, with a line on its outcome saying it did not end within the grace period, and anything it does or reports afterwards is ignored.

## Considered options

- **Running *after* tasks during a stop.** Rejected for the reasons above.
- **Leaving a task that outlasts the wait recorded as running**, as a killed process would. Rejected because it breaks a guarantee every reporter and every later run can otherwise rely on: once a run has ended, no task is running.
- **A marker of its own for such a task.** Rejected because Dagline treats it exactly as it treats any cancelled task: it never blocks a dependent and it runs again when the journal is continued.

## Consequences

- Only starting is suspended during the wait. Statuses keep moving: a task that fails still blocks its dependents at once, and a task that succeeds still moves its dependents from pending to ready, where they stay.
- A cancellation exception that escapes a task after a stop makes the task cancelled, whichever token caused it. Before a stop it is a failure.
- A task left behind may still be executing when the run returns. Dagline has let go of it, not ended it.
- One thing a task left behind does is not ignored: a checkpoint save throws. A save must never look as though it worked when nothing was written (see ADR 0006). A save made during the grace period, before the task is recorded as cancelled, succeeds.
- The grace period may be zero, to return at once, or unlimited, to wait for every running task however long it takes.
- A drain or a stop that arrives before anything has started starts nothing, and the run outcome is stopped.
- The core hooks no Ctrl+C and no process signal unless the app calls `ConsoleStop.Hook`, which turns a Ctrl+C on a run with no drain applied into a drain, a Ctrl+C on a draining run, whoever asked for the drain, into a stop, and a SIGTERM into a stop. A drain or a stop arrives from outside.
