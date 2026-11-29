# S5 Journal: module scan (steps 4, 7, 9)

Snapshot: e400198. All paths relative to the snapshot root. Every file in the slice was read in full (25 files, 1,875 lines,
`wc -l`). Followed out of the slice into `src/Dagline/Continuation.cs` (read in full), `Loop/StepCore.cs` (ctor 110-158,
start entries 295-330), `Loop/RunLoop.cs` (effects 190-260, fault path 385-415), `TaskInstance.cs` 55-72, `Run.cs` 123-125,
`tests/Dagline.TestSupport/JournalLine.cs`, `tests/Dagline.Tests/JournalCompatibilityTests.cs` (first 60 lines), the compatibility
journal file, and `FailedJournalWriteTests.cs` around the `JournalWriteException` assertions.

Searches (all `grep -rn --include=*.cs` over `src/` unless stated):
- usages of `JournalFile|JournalFold|EarlierSuccessAt|CheckpointAt|PathsNotInGraph|<each entry record>|JournalFlush|JournalWriteException`;
- JSON field / discriminator strings `taskSettled|runStarted|"entry"|checkpointSaved|setAside"` over `src tests samples docs benchmarks`;
- `JsonSerializer|Utf8JsonWriter|JsonDocument` over `src/`;
- each `JournalAccessException.<factory>(` and each `new Journal*Exception(`;
- `FileSystemFailure.Is|IsMissing`, `JournalLocation|JournalId.`;
- `WithWatchedFile` over `src tests`;
- history words `now|instead of|used to|old engine|no longer|was` in comment lines of the slice;
- `Environment.UserName|MachineName` over `src/Dagline`.

## A. Structure

### Types (lines; role; used by)
| Type | Lines | Role | Used by (outside the file) |
|---|---|---|---|
| `Journal` (public) | 175 | Closed choice New/Continue/None + internal test hook `WithWatchedFile`; `Open` dispatches to `JournalFile.Create/Open` | `RunOptions.Journal`, `Run.cs:123`, TestSupport `JournalFlushes`, `JournalWriteFailure` |
| `Journals` (public static) | 185 | List / IsValidId / Delete; directory enumeration | apps, tests |
| `JournalFile` (internal) | 389 | Create (dir create + dir fsync, id draw/retry, lock, header), Open (lock, read, fold, truncate, seek end), ReadAsync (listing), Append (serialize + flush per durability), Dispose | `Journal`, `Journals`, `RunLoop` |
| `JournalFold` | 150 | Pure fold of entries: runs, latest run, latest settle per path, set-asides, last status per path, checkpoints | `JournalFile`, `JournalSummary`, `Continuation`, `StepCore`, `StepCoreEffectTests` |
| `JournalEntry` + 8 records | 133 | The line format (System.Text.Json polymorphic); `TaskSettledEntry.Of(NodeSnapshot)`, `RunEndedEntry.IsOneARunRecords` | `JournalFile`, `JournalFold`, `Continuation`, `StepCore`, `TaskInstance`, `Effect`, `RunLoop` |
| `JournalJson` | 20 | Source-generated serializer options | `JournalFile` only |
| `JournalLock` | 92 | Lock-file claim (FileShare.None), ClaimToDelete (DeleteOnClose), IsInUse probe; errno/HResult mapping | `JournalFile`, `Journals` |
| `JournalId` | 47 | Id format, regex, generation | `JournalLocation`, `Journals` |
| `JournalLocation` | 53 | Directory+id, file/lock paths, `ThrowIfNotFound` | `Journal`, `Journals`, `JournalFile`, `JournalLock`, exceptions |
| `JournalInfo` (public) | 31 | Id/description/run number in `Snapshot.Journal` | `JournalFold.NextRun`, `SnapshotTaker` |
| `JournalListing`, `JournalSummary`, `JournalRunSummary`, `UnreadableJournal`, `JournalEnding` (public) | 30/87/28/28/23 | Listing results | `Journals` |
| `JournalFlush` (internal enum) | 11 | None / ToDisk per append | `StepCore` (5 sites), `Effect`, `RunLoop`, `JournalFile` |
| `JournalDurability` (public enum) | 41 | Per-run durability | `Journal`, `JournalFile` |
| 5 exceptions (public) | 88/30/34/26/38 | Access, Format, InUse, NotFound, Write | |
| `DirectoryEntries` | 60 | libc open/fsync/close on a directory (no-op on Windows) | `JournalFile` (2 sites) |
| `FileSystemFailure` | 17 | `Is` (IOException/UnauthorizedAccess), `IsMissing` | `JournalFile` 7, `Journals` 3, `JournalLock` 2, `RunLoop` 1 [verified] |
| `WatchedFileStream` | 59 | Test-hook stream wrapper | `Journal.WatchedFileJournal` only |

### Answers to the extra questions
- **One fold for continue and listing** [verified]. Both paths go through `JournalFile.ReadWholeLines` → `Read` → `JournalFold.Of`
  (`JournalFile.cs:129` listing, `:297` continue). `JournalSummary` is built from the fold (`JournalSummary.cs:12-22`); the run takes
  the same fold via `JournalFile.Fold` → `RunLoop.cs:75` → `StepCore`. Only `ReadForAppending` truncates (`:298`); the listing never
  writes.
- **Line format in one place?** Mostly [verified]. Field names are not written anywhere in `src/`; they are derived from the C#
  record parameter names of `JournalEntry.cs` by `JournalJson`'s camelCase policy, and discriminators are 8 literals in
  `JournalEntry.cs:25-32`. No other `src/` file touches JSON (the only `JsonSerializer` calls are `JournalFile.cs:141,378`). Places that
  know field names/values: (1) `JournalEntry.cs` (implicitly, via parameter names), (2) `JournalJson.cs` (naming policy, string
  enums), (3) `tests/Dagline.TestSupport/JournalLine.cs` (5 discriminator literals, `"entry"`, `"path"`, `"description"`; lines 14-18,
  41-42, 50), (4) the compatibility journal file. Consequences of the derivation [verified + inferred]:
  - Renaming a record parameter (C# refactor) silently changes the format; only `JournalCompatibilityTests` (4 tests) guards it.
  - `UseStringEnumConverter = true` means the file stores public enum member names of `NodeStatus`, `FailureKind`, `RunOutcome`
    (compat file holds `"status":"Succeeded"`, `"failure":"Reported"`, `"outcome":"Incomplete"`). Renaming a public enum member is a
    format break. [verified]
  - `RunStartedEntry.Cap` (`JournalEntry.cs:47,55`) is a GLOSSARY _Avoid_ term (`GLOSSARY.md:63`) frozen into the format; the doc
    comment says "The name is part of the journal format".
- **Reconciliation with the graph** [verified]: not in journal code. `Continuation.cs` (core, outside slice) decides earlier
  successes, set-asides (the after-rule walk) and unmatched-path counts, calling `JournalFold.EarlierSuccessAt` at 3 sites (`:35`,
  `:53`, `:123`) and `Paths` once (`:51`). A second, smaller consumer is `StepCore` ctor: `journal?.CheckpointAt(task.Path)` (`:139`)
  and `journal?.NextRun` (`:150`). Writing the result back is in `StepCore.EntriesOfTheStart` (`:310-328`: `RunStartedEntry` with
  the counts, one `SetAsideEntry` per set-aside). So: one place decides (Continuation), StepCore reads checkpoints/next-run directly
  from the fold, and StepCore builds every entry (5 `Record(` call sites, `:303,389,623,721,768,881`).
- **`Journal` mixing choice and mechanics** [verified]: the public type is thin on mechanics: each subclass's `Open` is one line
  delegating to `JournalFile`. It does carry the internal test hook (`WithWatchedFile`, `WatchedFileJournal`, `:121-174`), which
  forces the abstract `Open` to take `Func<Stream, Stream> writesThrough`. That parameter is threaded through 9 signatures:
  `Journal.Open` (abstract + 3 overrides + `WatchedFileJournal`), `JournalFile.Create`, `JournalFile.Open`, `WithHeader`,
  `ReadForAppending`, the `JournalFile` ctor; and `JournalFile` keeps two streams (`_file`, `_writes`) and flushes both
  (`:150-151`) solely for the hook (comment at `:148-149`). All production calls pass identity (`Journal.cs:122`).
  Durability is validated in `Journal` (`ThrowIfUndefined`) and applied only in `JournalFile` (3 checks: `:146`, `:186`, `:244`).
- **`JournalWriteException.Snapshot`** [verified]: constructed at exactly 1 site, `RunLoop.cs:241`, refusing a checkpoint save or
  clear; thrown to nobody else (doc `JournalWriteException.cs:4-8`, `Runner.cs:108`). `Snapshot` is read in 0 `src/`, sample or
  Spectre files and asserted in 1 test (`FailedJournalWriteTests.cs:320`). The exception's remarks (`:10-19`) restate the run-level
  failed-write policy (stop, grace period, Unrecorded, `JournalError`, Died) that `Runner.cs:101-111` and `Run.cs:52-54` also state:
  the same behaviour documented in 3 places.
- **Exception types**: 5 journal exceptions, all thrown [verified]. `JournalAccessException` 9 factories, each used ≥1 time
  (`grep -c` gave 2-3 incl. definition); Format 3 throw sites (`JournalFile.cs:349,352,365`); InUse 1 (`JournalLock.cs:74`);
  NotFound 2 (`JournalLocation.cs:46`, `JournalFile.cs:273`); Write 1 (`RunLoop.cs:241`). `UnreadableJournal.Exception` is typed
  `DaglineException` though only Format/Access can occur (`Journals.cs:68`).
- **Format versions** [verified]: `_version = 1` constant (`JournalFile.cs:34`); any other version is refused (`:350-356`). There is
  no per-version reader dispatch: only one version exists. `tests/Dagline.Tests/CompatibilityJournals/` holds 1 file,
  `20261111T041200Z-fa4fa4.journal` (version 1), used by `JournalCompatibilityTests` (4 tests). [inferred] A future v2 header that fails
  `RespectRequiredConstructorParameters` would surface as "first line is not a journal header" with `Version = null`, not as the
  version error, because the header is deserialised into the v1 `HeaderEntry` before the version is checked (`:348`).
- One v0.1.0 compatibility shim: `JournalFold.cs:33-34` normalises line breaks in descriptions of journals written before #131.
  `e79eea8` (#131) is after tag `v0.1.0` (`git merge-base --is-ancestor`), so released journals can contain them: the shim protects a
  real case. The comment narrates history ("written before ... were kept").

### Direction / leakage
- `JournalFold`, `Continuation`, `JournalSummary` are pure (no I/O) [verified]. `JournalFold` is built in tests directly
  (`StepCoreEffectTests.cs:40,86,113,140,208`).
- Policy reaching into detail: `StepCore` (step core) reads `Environment.UserName`/`MachineName` as field initialisers
  (`StepCore.cs:71-72`) to fill `RunStartedEntry` [verified]. The step core constructs every journal entry record (format types) and
  chooses each `JournalFlush` [verified]; `TaskSettledEntry.Of(NodeSnapshot)` couples the format record to the snapshot type
  (`JournalEntry.cs:96-108`). `TaskInstance.EarlierSuccess` takes a `TaskSettledEntry` (format type) directly (`TaskInstance.cs:61`).
- No public type exposes stream/file/JSON types [verified]. `JournalSummary` and `UnreadableJournal` have internal ctors.
- Cycle (type-level) [verified]: `JournalFile` ↔ `JournalFold` (file builds fold; fold's `Of` takes `HeaderEntry`, no back-ref to
  file) – not a cycle. `JournalLock` → `JournalAccessException`/`JournalInUseException` → `JournalLocation` → `JournalId` is acyclic.
  `JournalEntry.TaskSettledEntry.Of` → `NodeSnapshot` (core) while core → `JournalEntry`: a slice-level cycle Journal ↔ core.
- Wiring: `Run.Start` calls `options.Journal.Open(clock)` (`Run.cs:123`) and passes the `JournalFile` into `RunLoop`; one
  composition point [verified].

### Size / shape
- `JournalFile` 389 lines (>200) [verified]; it owns 7 concerns: directory creation + directory fsync, id collision retry
  (`while (true)`, `:72-80`, unbounded), lock claiming orchestration, header write, reading/format/version check, truncation of a
  cut line, serialisation + durability on append. No method > 40 lines; max nesting 2.
- Parameter counts: `JournalFile.Create` 5, `WithHeader` 5, `ReadForAppending` 4, ctor 4 (each includes `writesThrough`).
- No bool selector parameters; `JournalLock.Open(location, FileMode, FileOptions)` uses `mode is FileMode.Open` to pick the error
  message (`:78-80`).
- Shallow/pass-through types: `JournalListing` (2 lists), `JournalRunSummary`, `JournalInfo`, `UnreadableJournal` are data holders
  (public DTOs, not pass-through logic). `Journal`'s three subclasses are 1-line forwarders (3). `Journals.DeleteAsync` wraps sync
  `Delete` in a Task (no async I/O); `ListAsync` reads files asynchronously, but `JournalLock.IsInUse` and directory listing are sync.
- Dumping grounds: none in the slice. `FileSystemFailure` is a 2-predicate helper used in 4 files.

## B. Accretion residue
- Second implementation: none found of the fold or the format in `src/` [verified via the JSON grep]. Two read paths
  (`ReadAsync` via `MemoryStream`, `ReadForAppending` via the claimed stream) share `ReadWholeLines` [verified].
- "Not found" is checked twice on Open: `location.ThrowIfNotFound()` before the lock (`JournalFile.cs:95`, comment: to leave no
  lock file) and `IsMissing` after (`:270-274`) for the race; also twice in delete (`Journals.cs:147` and implicit). Deliberate.
- Validation asymmetry [verified]: the reader rejects a `runEnded` with an outcome a run never records (`JournalFile.cs:379`,
  `JournalEntry.cs:112-116`) but accepts a `taskSettled` with any `NodeStatus` (e.g. Running/Ready), which `LastStatusCounts`
  then tallies (`JournalFold.cs:51-56`).
- History-narrating comments: `JournalFold.cs:33` ("written before descriptions were kept as one line"). No other hits for the
  word list in comment lines of the slice (the remaining hits are behaviour descriptions, e.g. "no longer a header").
- Repeated closed-set switch: `JournalSummary.EndingOf` maps `RunOutcome` → `JournalEnding` (`:73-86`) with a throw default;
  `RunEndedEntry.IsOneARunRecords` lists the same 3 outcomes (`JournalEntry.cs:116`). Two sites know "which outcomes a run
  records" [verified].
- Feature placed where easiest: the test hook sits on the public `Journal` type and threads a parameter through the production
  open/create path (see A). The CODING_STANDARDS rule documents this as intentional (`CODING_STANDARDS.md:69`).
- `JournalFold.EarlierSuccessAt(NodePath)` and `(string)` overloads; `CheckpointAt` only takes `NodePath` [verified, minor].
- `git log` of `JournalWriteException.cs`: created in #53, touched in #92 and the engine rebuild #139; the "thrown only to a save"
  scope dates from #151/#159 (subject lines only).

## C. State and side effects
- Logic without I/O: the fold, continuation and summary mapping run without file system [verified]; reading/format parsing
  (`ReadWholeLines`/`Read`) is pure over bytes but private to `JournalFile`, reachable only through a real file.
- Shared mutable state: no statics except immutable `_encoding` (`JournalFile.cs:37`), `Journal.None` singleton (immutable), the
  generated regex. No `AsyncLocal`/`[ThreadStatic]` [verified]. `JournalFile` is documented not thread-safe; only the loop appends
  (`RunLoop.cs:253`). `WatchedFileStream._failed` is unsynchronised, single writer (loop) [verified]. `JournalFold` mutable during
  `Of`, read-only after; read by the loop thread only [inferred].
- File-handle lifetime [verified]: `JournalFile` owns the journal `FileStream` (bufferSize 0, `FileShare.Read`) and the lock
  `FileStream` (`FileShare.None`) from `Run.Start` until the `CloseJournal` effect (`RunLoop.cs:203`) or, on a loop fault,
  `LetGoOfTheJournal` (`RunLoop.cs:172,393-403`), which swallows any exception. Double dispose is harmless (`FileStream`).
  `OwningOnSuccess` (`JournalFile.cs:312-329`) releases both on a failed open. `Dispose` closes the file then the lock in `finally`.
- Temporal coupling [verified]: the lock must be taken before the file is opened (enforced inside `JournalFile`); the listing
  reads the file then probes the lock (`Journals.cs:61-62`), not atomic, and the probe momentarily claims the lock so a run starting
  at that instant gets `JournalInUseException` (documented, `Journals.cs:36-40`). A lock file left by a finished run persists until
  `DeleteAsync` (`JournalLock.cs:13-16`).
- Cross-cutting: file-system errors are classified by one predicate (`FileSystemFailure`) and wrapped by named factories
  (`JournalAccessException`) – structural, not copied. Cancellation: `ListAsync` checks per file and during the copy; `DeleteAsync`
  only before it starts; continue/create have none (sync at `Run.Start`).

## Not covered
- `StepCore` beyond the ctor and start entries (when each `Record` happens, the "write nothing after failure" guard): engine slice.
- `JournalDurabilityTests`, `JournalHoldingTests`, etc. read only by `[Test]` counts: FailedJournalWrite 12, GraphDiffersFromJournal 5,
  JournalCompatibility 4, JournalDeleting 16, JournalDurability 8, JournalHolding 22, JournalListing 38, Journal 16, PlainTextJournal 9.
- `docs/` and ADR text beyond the rules quoted in the task; `PublicAPI.*.txt`.
- Unix-specific behaviour (`DirectoryEntries`, errno mapping) not exercised.
