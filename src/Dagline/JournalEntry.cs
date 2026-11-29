using System.Text.Json.Serialization;

namespace Dagline;

/// <summary>
/// One line of a journal: one JSON object, whose <c>entry</c> property says which kind it is. Every time is UTC,
/// as <see cref="TimeProvider.GetUtcNow"/> gives it.
/// </summary>
/// <remarks>
/// <para>
/// The kinds are the format of the file, and <see cref="JournalFile"/> is the one type that reads and writes them.
/// The format is readable, with property names in whole words, and its layout is not an interface for consumers' code.
/// What is promised is compatibility: a later Dagline reads every format version an earlier release wrote, and the version 1
/// journal checked in beside the tests holds that promise. So an entry an earlier release wrote is never renamed, removed or
/// read differently, and a change an earlier release could not read raises <see cref="JournalFile"/>'s format version while the
/// reading of each earlier version stays. A test asserts on what a run does with a journal, never on the lines of one it wrote.
/// A member that may be <see langword="null"/> is left out of the line when it is, so its parameter has a default and comes last.
/// A new kind of entry is a record here with its own <see cref="JsonDerivedTypeAttribute"/>, and a case in <see cref="JournalFold"/>
/// when it changes what a later run reads.
/// </para>
/// <para>
/// Every name in the file is written down, never derived from C#: each kind's discriminator here, each member's
/// <see cref="JsonPropertyNameAttribute"/> on its record, and each stored value of <see cref="NodeStatus"/>,
/// <see cref="FailureKind"/> and <see cref="RunOutcome"/> in <see cref="JournalJson"/>'s converters. So renaming a C# record,
/// parameter or enum member never changes the file, and a new member or value is given its explicit name when it is added.
/// </para>
/// <para>
/// Progress, waiting, pending, ready and the status of a group are never recorded.
/// </para>
/// </remarks>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "entry")]
[JsonDerivedType(typeof(HeaderEntry), "header")]
[JsonDerivedType(typeof(RunStartedEntry), "runStarted")]
[JsonDerivedType(typeof(TaskStartedEntry), "taskStarted")]
[JsonDerivedType(typeof(TaskSettledEntry), "taskSettled")]
[JsonDerivedType(typeof(RunEndedEntry), "runEnded")]
[JsonDerivedType(typeof(SetAsideEntry), "setAside")]
[JsonDerivedType(typeof(CheckpointSavedEntry), "checkpointSaved")]
[JsonDerivedType(typeof(CheckpointClearedEntry), "checkpointCleared")]
internal abstract record JournalEntry;

/// <summary>The first line of every journal.</summary>
/// <param name="Version">The format version, which <see cref="JournalFile"/> checks before reading anything else.</param>
/// <param name="Id">The journal's id, as <see cref="JournalId"/> makes it.</param>
/// <param name="Created">When the journal was created, on the clock of its first run.</param>
/// <param name="Description">The description given at creation, or <see langword="null"/> for none.</param>
internal sealed record HeaderEntry(
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("created")] DateTimeOffset Created,
    [property: JsonPropertyName("description")] string? Description = null) : JournalEntry;

/// <summary>A run of the journal started.</summary>
/// <param name="Time">When the run started.</param>
/// <param name="User">The operating system user the run's process ran as.</param>
/// <param name="Machine">The name of the machine the run's process ran on.</param>
/// <param name="Cap">The max running tasks of the run. The name is part of the journal format.</param>
/// <param name="Limits">The size of each limit the run's graph names, by name.</param>
/// <param name="PathsNotInGraph">How many paths the journal held that are not a task of the run's graph.</param>
/// <param name="PathsNotInGraphUnsucceeded">How many of those had no success on record, or one that was set aside.</param>
internal sealed record RunStartedEntry(
    [property: JsonPropertyName("time")] DateTimeOffset Time,
    [property: JsonPropertyName("user")] string User,
    [property: JsonPropertyName("machine")] string Machine,
    [property: JsonPropertyName("cap")] int Cap,
    [property: JsonPropertyName("limits")] IReadOnlyDictionary<string, int> Limits,
    [property: JsonPropertyName("pathsNotInGraph")] int PathsNotInGraph,
    [property: JsonPropertyName("pathsNotInGraphUnsucceeded")] int PathsNotInGraphUnsucceeded) : JournalEntry;

/// <summary>
/// A run set aside the earlier success of a task that is <em>after</em> something which was not an earlier success in that run.
/// From here on the path has no success on record, until a later settle gives it one.
/// </summary>
/// <param name="Path">The path of the task.</param>
/// <param name="Time">When the run that set it aside started.</param>
internal sealed record SetAsideEntry(
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("time")] DateTimeOffset Time) : JournalEntry;

/// <summary>A task started running.</summary>
/// <param name="Path">The path of the task.</param>
/// <param name="Time">When it started.</param>
internal sealed record TaskStartedEntry(
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("time")] DateTimeOffset Time) : JournalEntry;

/// <summary>A task settled, with its whole outcome.</summary>
/// <param name="Path">The path of the task.</param>
/// <param name="Time">When it settled.</param>
/// <param name="Status">The status it settled with: succeeded, failed, blocked or cancelled.</param>
/// <param name="Detail">The detail lines kept.</param>
/// <param name="DetailOmitted">How many detail lines were not kept.</param>
/// <param name="Warnings">The warnings kept.</param>
/// <param name="WarningsOmitted">How many warnings were not kept.</param>
/// <param name="Message">The one-line message of its outcome, or <see langword="null"/> for none.</param>
/// <param name="Failure">Why it failed, for a failed task.</param>
/// <param name="BlockedBy">The path of the failed task that blocked it, for a blocked task.</param>
internal sealed record TaskSettledEntry(
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("time")] DateTimeOffset Time,
    [property: JsonPropertyName("status")] NodeStatus Status,
    [property: JsonPropertyName("detail")] IReadOnlyList<string> Detail,
    [property: JsonPropertyName("detailOmitted")] int DetailOmitted,
    [property: JsonPropertyName("warnings")] IReadOnlyList<string> Warnings,
    [property: JsonPropertyName("warningsOmitted")] int WarningsOmitted,
    [property: JsonPropertyName("message")] string? Message = null,
    [property: JsonPropertyName("failure")] FailureKind? Failure = null,
    [property: JsonPropertyName("blockedBy")] string? BlockedBy = null) : JournalEntry
{
    /// <summary>The entry for a task that has just settled, as its snapshot shows it: its status and its whole outcome.</summary>
    public static TaskSettledEntry Of(NodeSnapshot settled, DateTimeOffset time)
    {
        var outcome = settled.Outcome;

        return new(
            settled.Path.ToString(),
            time,
            settled.Status,
            outcome.Detail.Lines,
            outcome.Detail.Omitted,
            outcome.Warnings.Lines,
            outcome.Warnings.Omitted,
            outcome.Message,
            outcome.Failure,
            outcome.BlockedBy?.ToString());
    }

    /// <summary>
    /// The outcome this entry recorded, apart from its status, as a task instance holds it. A method and not a property, so that the
    /// journal never writes it as a field of the entry. A blocked-by path that is not a valid path, which Dagline never writes, is read
    /// as none.
    /// </summary>
    public Outcome ToOutcome() => new(
        Message,
        new KeptLines(Detail, DetailOmitted),
        new KeptLines(Warnings, WarningsOmitted),
        Failure,
        NodePath.TryParse(BlockedBy, out var cause) ? cause : null);
}

/// <summary>A run of the journal ended with a run outcome.</summary>
/// <param name="Time">When the run ended.</param>
/// <param name="Outcome">How it ended.</param>
internal sealed record RunEndedEntry(
    [property: JsonPropertyName("time")] DateTimeOffset Time,
    [property: JsonPropertyName("outcome")] RunOutcome Outcome) : JournalEntry
{
    /// <summary>
    /// Whether <see cref="Outcome"/> is one a run records at its end: complete, incomplete or stopped. An unrecorded run never
    /// writes its end, since its journal could no longer be written, so a line that says one ended unrecorded, or gives a number
    /// that is no run outcome, was not written by Dagline.
    /// It is computed from <see cref="Outcome"/> and never written: the line holds only what the run recorded.
    /// </summary>
    [JsonIgnore]
    public bool IsOneARunRecords => Outcome is RunOutcome.Complete or RunOutcome.Incomplete or RunOutcome.Stopped;
}

/// <summary>A running task saved a checkpoint, which replaces any it had.</summary>
/// <param name="Path">The path of the task.</param>
/// <param name="Time">When it saved it.</param>
/// <param name="Text">The checkpoint, never empty: saving an empty text is clearing.</param>
internal sealed record CheckpointSavedEntry(
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("time")] DateTimeOffset Time,
    [property: JsonPropertyName("text")] string Text) : JournalEntry;

/// <summary>A running task cleared the checkpoint it had.</summary>
/// <param name="Path">The path of the task.</param>
/// <param name="Time">When it cleared it.</param>
internal sealed record CheckpointClearedEntry(
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("time")] DateTimeOffset Time) : JournalEntry;
