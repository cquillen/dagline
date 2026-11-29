namespace Dagline;

/// <summary>
/// The app's choice of journal for a run: a new journal, a given journal to continue, or none. The choice is required,
/// so that running with no journal is visible in the code, and Dagline never makes it: not even when exactly one journal is unfinished.
/// </summary>
/// <remarks>
/// <para>
/// A choice only describes what the run will do. Nothing touches the disk until <see cref="Runner.RunAsync"/>, which opens or creates
/// the journal before the run exists.
/// </para>
/// <para>
/// There is no default directory, so that continuing never depends on where the command was launched. An app with more than one
/// kind of graph gives each kind a directory of its own.
/// </para>
/// <para>The set of choices is closed: a type outside Dagline cannot derive from this class.</para>
/// </remarks>
public abstract class Journal
{
    /// <summary>What a journal's entries survive when its choice names no durability: they are flushed to the disk.</summary>
    internal const JournalDurability DefaultDurability = JournalDurability.FlushedToDisk;

    private protected Journal()
    {
    }

    /// <summary>No journal: the run records nothing, and a later run cannot continue it.</summary>
    public static Journal None { get; } = new NoJournal();

    /// <summary>
    /// A new journal in <paramref name="directory"/>, which a later run can continue.
    /// </summary>
    /// <param name="directory">
    /// The directory the journal goes in. <see cref="Runner.RunAsync"/> creates it, and any directory above it, if it does not exist.
    /// </param>
    /// <param name="description">
    /// Free text that tells this journal apart from others in the same directory. It is fixed at creation and never changes, and
    /// is kept on one line: each line break in it becomes a space. <see langword="null"/> or empty means none.
    /// </param>
    /// <param name="durability">
    /// What this run's entries survive: <see cref="JournalDurability.FlushedToDisk"/>, the default, or
    /// <see cref="JournalDurability.HandedToOperatingSystem"/>. A run that continues the journal chooses afresh.
    /// </param>
    /// <returns>The choice, to set as <see cref="RunOptions.Journal"/>.</returns>
    /// <remarks>
    /// <para>
    /// The run that creates the journal generates its id from the UTC time on <see cref="RunOptions.TimeProvider"/> as
    /// <c>yyyyMMddTHHmmssZ</c>, then a hyphen and six random lowercase hex digits, as in <c>20261111T041200Z-a3f9c2</c>.
    /// The id sorts by age, can be typed, and is the name of the journal's file, <c>&lt;id&gt;.journal</c>. When a file of that name
    /// already exists, a new suffix is drawn. <see cref="Snapshot.Journal"/> carries the id, from the first event of the run on.
    /// </para>
    /// <para>
    /// The journal's first line is written while it is created, before the run exists. With
    /// <see cref="JournalDurability.FlushedToDisk"/> it is flushed to the disk, and on a Unix system so are the entries of its
    /// directory and of the parent of each directory created, so that the new file's path survives a power cut. With
    /// <see cref="JournalDurability.HandedToOperatingSystem"/> none of these is flushed. Its lock file,
    /// <c>&lt;id&gt;.lock</c>, is created beside it. <see cref="Runner.RunAsync"/> throws <see cref="JournalAccessException"/> when the
    /// directory, the lock file or the journal cannot be created, or the first line cannot be written.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="directory"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="directory"/> is empty or only white space.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="durability"/> is not a member of <see cref="JournalDurability"/>.</exception>
    public static Journal New(string directory, string? description = null, JournalDurability durability = DefaultDurability)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ThrowIfUndefined(durability);

        return new NewJournal(directory, LineBreaks.OneLineOrNone(description), durability);
    }

    /// <summary>
    /// The journal <paramref name="id"/> in <paramref name="directory"/>, for a run that continues it: a task the journal records as
    /// succeeded is an earlier success and does not run, unless its success is set aside, and every other task runs.
    /// </summary>
    /// <param name="directory">The directory the journal is in.</param>
    /// <param name="id">The journal's id, as <see cref="JournalInfo.Id"/> gave it.</param>
    /// <param name="durability">
    /// What this run's entries survive: <see cref="JournalDurability.FlushedToDisk"/>, the default, or
    /// <see cref="JournalDurability.HandedToOperatingSystem"/>, whatever the runs before it chose.
    /// </param>
    /// <returns>The choice, to set as <see cref="RunOptions.Journal"/>.</returns>
    /// <remarks>
    /// <para>
    /// A task whose latest settle in the journal is a success, with no set-aside recorded since, is an <em>earlier success</em>
    /// unless this run sets it aside, as below: it is succeeded from the start of the run,
    /// with its message, detail lines and warnings and the time it succeeded, and no start time. It does not run, no event is
    /// published for it, and a dependency of either kind on it is met from the start. Every other task starts pending, whether it
    /// failed, was blocked or cancelled, or was never reached.
    /// </para>
    /// <para>
    /// A task that is <em>after</em> something keeps its earlier success only when everything it is after is an earlier success in
    /// this run. Otherwise its success is set aside: it starts pending and its body runs again, its path is in
    /// <see cref="Snapshot.SetAside"/>, and the journal records the set-aside before any task starts. The rule is applied in
    /// dependency order, so it spreads through <em>after</em> dependencies and never through <em>requires</em>. The bodies that run
    /// are those of every task that is not an earlier success, set-aside tasks included.
    /// </para>
    /// <para>
    /// The run may use a different <see cref="RunOptions.MaxRunningTasks"/>, different limit sizes and a different durability from
    /// the runs before it. A journal whose latest run was complete
    /// can be continued like any other: with an unchanged graph the run is complete at once, and a path the graph gained runs.
    /// </para>
    /// <para>
    /// <see cref="Runner.RunAsync"/> throws <see cref="JournalNotFoundException"/> when the directory has no journal with the id,
    /// <see cref="JournalInUseException"/> when another run holds it, <see cref="JournalAccessException"/> when it cannot be opened or
    /// read, and <see cref="JournalFormatException"/> when it cannot be read as a journal. <see cref="Journals.ListAsync"/> lists the
    /// journals in a directory, to choose one from.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="directory"/> or <paramref name="id"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="directory"/> is empty or only white space, or <paramref name="id"/> is not in the id format, so that an id can
    /// never name a file outside the directory.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="durability"/> is not a member of <see cref="JournalDurability"/>.</exception>
    public static Journal Continue(string directory, string id, JournalDurability durability = DefaultDurability)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ThrowIfUndefined(durability);

        return new ContinuedJournal(JournalLocation.Of(directory, id), durability);
    }

    /// <summary>Opens the journal the choice names, before the run exists: <see langword="null"/> for no journal.</summary>
    internal JournalFile? Open(TimeProvider clock) => Open(clock, file => file);

    /// <summary>
    /// The one internal test hook on a journal: the same choice, but once the journal is opened, the first write to its file for
    /// whose text <paramref name="failureOf"/> gives an <see cref="IOException"/> throws it, every other write reaches the real
    /// file, and <paramref name="flushedToDisk"/> is called at each flush of the file to the disk. It applies to this journal alone,
    /// and can be put on a choice that already has it. Only the shared test support calls it, which is what
    /// <c>InternalsVisibleTo</c> opens to.
    /// </summary>
    /// <param name="failureOf">
    /// Given the text of each write, one or more whole lines of the journal: the failure to throw in place of that write, or
    /// <see langword="null"/> to let it through.
    /// </param>
    /// <param name="flushedToDisk">Called just before each flush of the journal's file to the disk, on the thread that makes it.</param>
    internal Journal WithWatchedFile(Func<string, IOException?> failureOf, Action flushedToDisk)
        => new WatchedFileJournal(this, failureOf, flushedToDisk);

    /// <summary>
    /// Opens the journal the choice names, writing to its file through the stream <paramref name="writesThrough"/> makes of the file's
    /// own: <see langword="null"/> for no journal.
    /// </summary>
    private protected abstract JournalFile? Open(TimeProvider clock, Func<Stream, Stream> writesThrough);

    private sealed class NoJournal : Journal
    {
        private protected override JournalFile? Open(TimeProvider clock, Func<Stream, Stream> writesThrough) => null;
    }

    private static void ThrowIfUndefined(JournalDurability durability)
    {
        if (!Enum.IsDefined(durability))
        {
            throw new ArgumentOutOfRangeException(nameof(durability), durability, "The durability is not one of the choices.");
        }
    }

    private sealed class NewJournal(string directory, string? description, JournalDurability durability) : Journal
    {
        private protected override JournalFile Open(TimeProvider clock, Func<Stream, Stream> writesThrough)
            => JournalFile.Create(directory, description, durability, clock, writesThrough);
    }

    private sealed class ContinuedJournal(JournalLocation location, JournalDurability durability) : Journal
    {
        private protected override JournalFile Open(TimeProvider clock, Func<Stream, Stream> writesThrough)
            => JournalFile.Open(location, durability, writesThrough);
    }

    private sealed class WatchedFileJournal(Journal journal, Func<string, IOException?> failureOf, Action flushedToDisk) : Journal
    {
        private protected override JournalFile? Open(TimeProvider clock, Func<Stream, Stream> writesThrough)
            => journal.Open(clock, file => new WatchedFileStream(writesThrough(file), failureOf, flushedToDisk));
    }
}
