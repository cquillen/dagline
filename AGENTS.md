# Agent instructions

Dagline: an in-process .NET 10 library for running DAGs of tasks in CLI apps, with a Spectre.Console terminal UI.

## Commands

- Build: `dotnet build`
- Test all: `dotnet test` (TUnit on Microsoft.Testing.Platform)
- Test one: `dotnet test --project tests/Dagline.Tests -- --treenode-filter "/*/*/ClassName/MethodName"`
- Measure a run: `dotnet run -c Release --project benchmarks/Dagline.Benchmarks` (BenchmarkDotNet; minutes, not part of `dotnet test`)
- Pack: `dotnet pack -c Release` → `artifacts/package/release/`
- Docs preview: `dotnet tool restore && dotnet docfx docs/docfx.json --serve`

## Layout

- `src/Dagline`: core engine, NuGet package
- `src/Dagline.Spectre`: Spectre.Console UI, NuGet package
- `src/Dagline.Testing`: helpers for consumers' test projects (the scripted run, the task harness built on it, and the instant clock), NuGet package
- `tests/*.Tests`: one TUnit project per package, `tests/Dagline.Testing.Tests` among them
- `tests/Dagline.TestSupport`: helpers the test projects share (recording reporter, paused task bodies, journal helpers; the scripted run itself is `ScriptedRun` in `Dagline.Testing`); holds no tests, never packed
- `samples/`: runnable console apps
- `samples/Dagline.Samples.Batch`: the acceptance sample, about 1,500 tasks over 10 shards of 75 tenants, run against a fake entity store and a fake job scheduler
- `samples/Dagline.Samples.Batch.Tests`: the sample's four harness tests, written as a consumer's; the acceptance test of `Dagline.Testing` and the worked example its docs point to
- `benchmarks/Dagline.Benchmarks`: what a whole run costs in time and allocation, per scenario; never packed, holds no tests
- `docs/`: DocFX site, published to GitHub Pages

## Rules

- `src/Dagline` must never reference Spectre.Console or any UI or console library.
- `src/Dagline.Testing` references `Dagline` only: never a test framework, an assertion library, Spectre.Console or Microsoft's fake clock. It is built on Dagline's public API only: no `InternalsVisibleTo`. `Dagline` gains a public member for it only as a seam an ADR names, documented like any other public member, as the run's host is (`IRunHost` and `Run.Start` with a host, ADR 0015, for the scripted run).
- Package versions go only in `Directory.Packages.props`. No `Version=` on a `PackageReference`.
- Tests: TUnit `[Test]` with Shouldly assertions only (not TUnit's `Assert.That`).
- Nullable on, file-scoped namespaces, LF line endings, `.editorconfig` style.
- Every public type and member needs an XML doc comment (CS1591 is an error in CI). These comments become the published API reference: write them for that reader, with as much behavioural and implementation detail as they would want (ordering, concurrency, failure modes).
- Inside the code, names and structure are the documentation. Reserve `//` comments for the surprising: a non-obvious reason, a workaround, a constraint the code cannot show.
- Factoring and design rules live in `CODING_STANDARDS.md`. Read it before writing or reviewing C#.
- Each package lists its public surface in `PublicAPI.Shipped.txt` and `PublicAPI.Unshipped.txt`. A change to public API updates `PublicAPI.Unshipped.txt` in the same PR (`RS0016`/`RS0017`; see `CONTRIBUTING.md`). `Dagline` and `Dagline.Testing` are `IsAotCompatible`: fix any trim or AOT warning, never suppress it.
- Any change to public API or behaviour updates `docs/` and `CHANGELOG.md` (`[Unreleased]`) in the same PR.
- Keep the GitHub Pages docs site current: each new feature gets user-facing docs in `docs/articles/` (new page or section, added to `toc.yml`), and replace TODO stubs as the features they describe land.
- Never commit to `main`. Use a branch and PR. Versions come from git tags (MinVer); never set `<Version>`.

## Architecture conventions

Module map of `src/Dagline`. It has one public namespace. Its files are flat, apart from the engine's `Loop/` folder, so a module is the set of types named here, not a folder:

- **Graph**: building and validating a graph once, into an indexed and immutable form (`GraphBuilder`, `TaskNode`, `GroupNode`, `NodePath`, `Graph`, `GraphValidation`, `DependencyCycles`).
- **Rules**: answers over the closed sets and the graph (`NodeStatusRules`, `NodeStatusExtensions`, `DependencyKindRules`, `RunOutcomeExtensions`, `GracePeriodRules`, `ClockWaitRules`, `Continuation`, `Slots`, `HeldTasks`, `Loop/UnmetDependencies`).
- **Engine**: one run. The step core turns each input into ordered effects, and the loop carries them out through the host (`Loop/StepCore`, `Loop/RunLoop`, `Loop/Inbox`, `Loop/Input`, `Loop/Effect`, `Loop/HostedDelivery` for the reporters' queues, `Run`, `Runner`, `RunSettings`).
- **Task side**: what a body gets. Kept reports become inputs, and progress and the counts beyond the kept go on the task's sample (`TaskContext`, `Loop/LoopTaskRun`, `Loop/TaskSample`, `Loop/CheckpointSave`).
- **Task record**: the core's home for each task's status and outcome, `TaskInstance` with its `Outcome` and the `BodyEnding` it settles from, and, beside it, the home of every task's checkpoint, `Loop/TaskCheckpoints`, which the step core owns as `StepCore.Checkpoints`.
- **Journal**: the file, the codec with its names pinned in code (ADR 0017), the lock, the one fold and the listing (`JournalFile`, `JournalEntry`, `JournalJson`, `JournalLock`, `JournalFold`, `Journals`).
- **Read model**: the snapshot types, the events, the reporter contract and the one snapshot builder (`Snapshot`, `NodeSnapshot`, `RunEvent`, `IReporter`, `ISnapshotSource`, `SnapshotTaker`, `RollUp`, `KeptLines`). The loop's `Loop/CurrentSnapshot` publishes the snapshots and lays the latest progress over a read.
- **Plain text**: the plain-text reporter and its wording (`PlainTextReporter`, `PlainTextLines`, `CountsText`, `DurationText`).
- **Console stop**: Ctrl+C and SIGTERM to a drain or a stop (`ConsoleStop`).

Where new code goes:

- **A new kind of task report**: one `InputKind`, one method on `TaskContext`, and one field on `Outcome`. `TaskInstance` holds the field among its plain outcome fields, and only `TaskInstance.CurrentOutcome` and `TaskInstance.Take` copy them. Beyond the instance the `Outcome` goes whole: the snapshot holds it, and `TaskSettledEntry.Of` and `TaskSettledEntry.ToOutcome` are the one mapping to and from the journal. Kept lines go through `KeptLines`.
- **A new run option**: a member of `RunOptions`, with its default defined once, on the option, if it has one. A reference-typed option's `init` setter refuses a null; any other check is made once, in `RunSettings.From`, which gathers every problem into one `RunConfigurationException`, and the run reads the checked value from `RunSettings`.
- **A new rule over a closed set** (a status, a dependency kind, a run outcome): one member on the type that owns the set's rules, such as `NodeStatusRules`, `DependencyKindRules` or `RunOutcomeExtensions`. Never a second switch.
- **Anything a reporter must not infer**: a snapshot member, or a member of the event, decided by a rule the core owns, such as `StopState.Reason` or `RunEnded.JournalListsTheRunAsDied`. Wording stays in each reporter.
- **A journal field or entry kind**: an explicit JSON name, and a version 1 fixture in `tests/Dagline.Tests/CompatibilityJournals` covering it, in the same change (ADR 0017).
- **The read model** (the snapshot types, the events, `SnapshotTaker` and `RollUp`) never references `TaskInstance`, `Slots`, the loop's types or the task's sample. `SnapshotTaker` is handed a narrow view of them.

Tests:

- **Order-dependent behaviour** (a drain, a stop, the grace period, a limit, the max running tasks, a reporter that falls behind, a read mid-run): one `ScriptedRun`, run once.
- **Everything else**: a whole run through the public API.
- **Journals**: `QuickJournal` unless durability is the subject. A durability test is `[NotInParallel(DiskHeavy.Key)]`.
- **Shared helpers**: observe a run with `RecordingReporter` (`RecordingReporter.HeldAt` holds one call open), and hold a body with `PausedBody` or `StoppedBody`. No private reporter or body duplicates one of them; a private one does what they do not, such as failing, blocking, or reading the flush count at each call.
- **A helper used by one project lives in that project**, as `TestGraphs` and `DiskHeavy` live in `tests/Dagline.Tests` and `HeldBefore` and `WaitingBody` in `tests/Dagline.Spectre.Tests`. `tests/Dagline.TestSupport` holds the helpers that more than one test project uses.

## Agent skills

### Issue tracker

GitHub Issues for this repository, via the `gh` CLI. See `docs/agents/issue-tracker.md`.

### Triage labels

Default vocabulary: `needs-triage`, `needs-info`, `ready-for-agent`, `ready-for-human`, `wontfix`. See `docs/agents/triage-labels.md`.

### Domain docs

Single-context: root `GLOSSARY.md` plus `docs/adr/`, created lazily. See `docs/agents/domain.md`.
