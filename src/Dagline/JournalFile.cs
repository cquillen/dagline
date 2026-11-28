using System.Text;
using System.Text.Json;

namespace Dagline;

/// <summary>
/// One journal's file: the one type that knows the file format. Open for one run, it holds the journal, reads every entry when it
/// is opened, folds them, and from then on only appends. A listing reads a journal through it without holding it.
/// </summary>
/// <remarks>
/// <para>
/// The file is UTF-8 text with one JSON object per line, each line ending in a line feed, appended only. The first line is a
/// <see cref="HeaderEntry"/> with the format version, which is <see cref="_version"/>. A file in a version this Dagline does not
/// know is refused before anything else in it is read, never half read.
/// </para>
/// <para>
/// A flush here reaches the disk: <see cref="FileStream.Flush(bool)"/> with <see langword="true"/>, which the asynchronous flush of a
/// file stream does not do. The stream has no buffer of its own, so each append reaches the operating system in one write
/// whether it is flushed or not, and appends land in the file in the order they were made.
/// </para>
/// <para>
/// The run's <see cref="JournalDurability"/> is applied here and nowhere else: the recorder asks for a flush where the promise of
/// <see cref="JournalDurability.FlushedToDisk"/> needs one, and with <see cref="JournalDurability.HandedToOperatingSystem"/> the
/// file makes none, of its header and its directory's entries included. So every append reaches the operating system at the same
/// moments under either choice.
/// </para>
/// <para>
/// Opening checks in the order a run needs: the lock (<see cref="JournalLock"/>), then the file, then what it holds.
/// It is not thread-safe: only the run's loop appends, one write at a time (ADR 0015).
/// </para>
/// </remarks>
internal sealed class JournalFile : IDisposable
{
    private const int _version = 1;
    private const byte _lineFeed = (byte)'\n';

    private static readonly UTF8Encoding _encoding = new(encoderShouldEmitUTF8Identifier: false);

    private readonly FileStream _file;
    private readonly Stream _writes;
    private readonly JournalLock _claim;
    private readonly JournalDurability _durability;

    private JournalFile(ClaimedFile claimed, JournalDurability durability, Func<Stream, Stream> writesThrough, JournalFold fold)
    {
        _file = claimed.Stream;
        _writes = writesThrough(claimed.Stream);
        _claim = claimed.Claim;
        _durability = durability;
        Fold = fold;
    }

    /// <summary>What the journal held when it was opened.</summary>
    public JournalFold Fold { get; }

    /// <summary>
    /// Creates a new journal in <paramref name="directory"/>, creating the directory if it is missing, with an id from the time on
    /// <paramref name="clock"/>, and holds it with <paramref name="durability"/>. The header is written before this returns, and with
    /// <see cref="JournalDurability.FlushedToDisk"/> flushed, and on Unix systems the directory's entries too, and those of the
    /// parent of each directory created, so that the new file's path survives a crash. If a file with the id drawn
    /// already exists, or another run has claimed that id, a new suffix is drawn. Every write, the header's included, goes through
    /// the stream <paramref name="writesThrough"/> makes of the file's own: the file's own stream itself, except under the test hook.
    /// </summary>
    /// <exception cref="JournalAccessException">
    /// The directory, the lock file or the journal cannot be created, or the header cannot be written.
    /// </exception>
    public static JournalFile Create(
        string directory, string? description, JournalDurability durability, TimeProvider clock, Func<Stream, Stream> writesThrough)
    {
        CreateDirectory(directory, durability);
        var created = clock.GetUtcNow();
        while (true)
        {
            var location = JournalLocation.New(directory, created);
            if (TryClaimNew(location) is { } claimed)
            {
                var header = new HeaderEntry(_version, location.Id, created, description);
                return OwningOnSuccess(claimed, () => WithHeader(claimed, durability, writesThrough, header, location));
            }
        }
    }

    /// <summary>
    /// Claims the journal at <paramref name="location"/>, then opens it, reads and folds it, and readies it for appending through the
    /// stream <paramref name="writesThrough"/> makes of the file's own, as <see cref="Create"/> does, with
    /// <paramref name="durability"/> whatever the runs before it chose.
    /// </summary>
    /// <exception cref="JournalNotFoundException">The directory has no journal with that id.</exception>
    /// <exception cref="JournalInUseException">Another run has claimed the journal.</exception>
    /// <exception cref="JournalAccessException">The lock file or the journal cannot be opened or read.</exception>
    /// <exception cref="JournalFormatException">The file cannot be read as a journal.</exception>
    public static JournalFile Open(JournalLocation location, JournalDurability durability, Func<Stream, Stream> writesThrough)
    {
        // Checked before the lock is taken, so that an id with no journal leaves no lock file behind.
        location.ThrowIfNotFound();

        var claimed = ClaimExisting(location);
        return OwningOnSuccess(claimed, () => ReadForAppending(claimed, durability, writesThrough, location));
    }

    /// <summary>
    /// Reads and folds the journal file at <paramref name="location"/> without holding it, as a listing does. A run may be appending
    /// to it meanwhile: what the run had written by then is read.
    /// </summary>
    /// <exception cref="FileNotFoundException">The file is not there, or no longer.</exception>
    /// <exception cref="JournalAccessException">The file cannot be opened or read.</exception>
    /// <exception cref="JournalFormatException">The file cannot be read as a journal.</exception>
    public static async Task<JournalFold> ReadAsync(JournalLocation location, CancellationToken cancellationToken)
    {
        var path = location.FilePath;
        using var bytes = new MemoryStream();
        try
        {
            // Shared for delete as well, so that a listing never stands in the way of deleting a journal.
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 4096,
                useAsync: true);
            await stream.CopyToAsync(bytes, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception cannotOpen) when (FileSystemFailure.Is(cannotOpen) && !FileSystemFailure.IsMissing(cannotOpen))
        {
            throw JournalAccessException.FileNotRead(location, cannotOpen);
        }

        return ReadWholeLines(bytes.GetBuffer(), (int)bytes.Length, path).Fold;
    }

    /// <summary>
    /// Appends <paramref name="entries"/> in one write, one line each, and flushes them to the disk when <paramref name="flush"/>
    /// says so and the journal's durability is <see cref="JournalDurability.FlushedToDisk"/>. Entries written together share one flush.
    /// </summary>
    public void Append(IReadOnlyList<JournalEntry> entries, JournalFlush flush)
    {
        using var lines = new MemoryStream();
        foreach (var entry in entries)
        {
            JsonSerializer.Serialize(lines, entry, JournalJson.Default.JournalEntry);
            lines.WriteByte(_lineFeed);
        }

        _writes.Write(lines.GetBuffer().AsSpan(0, (int)lines.Length));
        if (flush is JournalFlush.ToDisk && FlushesToDisk)
        {
            // What writes to the file reaches no disk, and is flushed only so that the test hook sees each flush to the disk. The
            // file itself is flushed after it: only a file stream's flush reaches the disk.
            _writes.Flush();
            _file.Flush(flushToDisk: true);
        }
    }

    /// <summary>Closes the file and lets go of the journal, so that a later run can continue it at once, even when closing the file throws.</summary>
    public void Dispose()
    {
        try
        {
            _file.Dispose();
        }
        finally
        {
            _claim.Dispose();
        }
    }

    private bool FlushesToDisk => _durability is JournalDurability.FlushedToDisk;

    /// <summary>
    /// Creates <paramref name="directory"/> and any missing directory above it, and with <see cref="JournalDurability.FlushedToDisk"/>
    /// on a Unix system flushes the entries of the parent of each one created, so that the path to the new journal survives a crash
    /// as its name does.
    /// </summary>
    private static void CreateDirectory(string directory, JournalDurability durability)
    {
        try
        {
            var missing = new List<string>();
            for (var path = Path.GetFullPath(directory); path is not null && !Directory.Exists(path); path = Path.GetDirectoryName(path))
            {
                missing.Add(path);
            }

            Directory.CreateDirectory(directory);
            if (durability is JournalDurability.FlushedToDisk)
            {
                missing.ForEach(created => DirectoryEntries.Flush(Path.GetDirectoryName(created)!));
            }
        }
        catch (Exception cannotCreate) when (FileSystemFailure.Is(cannotCreate))
        {
            throw JournalAccessException.DirectoryNotCreated(directory, cannotCreate);
        }
    }

    /// <summary>
    /// Claims a new journal at <paramref name="location"/> and creates its file, or gives <see langword="null"/> when the id drawn is
    /// taken: another run has claimed it, or a file of that name exists.
    /// </summary>
    /// <exception cref="JournalAccessException">The lock file or the journal cannot be created.</exception>
    private static ClaimedFile? TryClaimNew(JournalLocation location)
    {
        JournalLock claim;
        try
        {
            claim = JournalLock.Claim(location);
        }
        catch (JournalInUseException)
        {
            return null;
        }

        try
        {
            return new ClaimedFile(
                new FileStream(location.FilePath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read, bufferSize: 0),
                claim);
        }
        catch (IOException) when (File.Exists(location.FilePath))
        {
            claim.Dispose();
            return null;
        }
        catch (Exception cannotCreate) when (FileSystemFailure.Is(cannotCreate))
        {
            claim.Dispose();
            throw JournalAccessException.FileNotCreated(location, cannotCreate);
        }
    }

    /// <summary>
    /// A new journal: writes <paramref name="header"/>, and with <see cref="JournalDurability.FlushedToDisk"/> flushes it to the disk,
    /// then, on a Unix system, the directory's entries, so that the new file's name survives a crash.
    /// </summary>
    /// <exception cref="JournalAccessException">The header or the directory's entries cannot be written.</exception>
    private static JournalFile WithHeader(
        ClaimedFile claimed, JournalDurability durability, Func<Stream, Stream> writesThrough, HeaderEntry header, JournalLocation location)
    {
        var file = new JournalFile(claimed, durability, writesThrough, JournalFold.Of(header, []));
        try
        {
            file.Append([header], JournalFlush.ToDisk);
            if (file.FlushesToDisk)
            {
                DirectoryEntries.Flush(location.Directory);
            }
        }
        catch (Exception cannotWrite) when (FileSystemFailure.Is(cannotWrite))
        {
            throw JournalAccessException.HeaderNotWritten(location, cannotWrite);
        }

        return file;
    }

    /// <summary>Claims the journal at <paramref name="location"/> and opens its file.</summary>
    /// <exception cref="JournalNotFoundException">The file is gone since it was found.</exception>
    /// <exception cref="JournalInUseException">Another run has claimed the journal.</exception>
    /// <exception cref="JournalAccessException">The lock file or the journal cannot be opened.</exception>
    private static ClaimedFile ClaimExisting(JournalLocation location)
    {
        var claim = JournalLock.Claim(location);
        try
        {
            return new ClaimedFile(
                new FileStream(location.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.Read, bufferSize: 0),
                claim);
        }
        catch (Exception missing) when (FileSystemFailure.IsMissing(missing))
        {
            claim.Dispose();
            throw new JournalNotFoundException(location, missing);
        }
        catch (Exception cannotOpen) when (FileSystemFailure.Is(cannotOpen))
        {
            claim.Dispose();
            throw JournalAccessException.FileNotOpened(location, cannotOpen);
        }
    }

    /// <summary>
    /// Reads and folds the whole lines of a journal just opened, cuts off a final line a killed process left short, and moves to
    /// the end for appending.
    /// </summary>
    /// <exception cref="JournalAccessException">The file cannot be read.</exception>
    /// <exception cref="JournalFormatException">The file cannot be read as a journal.</exception>
    private static JournalFile ReadForAppending(
        ClaimedFile claimed, JournalDurability durability, Func<Stream, Stream> writesThrough, JournalLocation location)
    {
        var path = location.FilePath;
        var stream = claimed.Stream;
        try
        {
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            var (fold, wholeLength) = ReadWholeLines(bytes, bytes.Length, path);
            stream.SetLength(wholeLength);
            stream.Seek(0, SeekOrigin.End);
            return new JournalFile(claimed, durability, writesThrough, fold);
        }
        catch (Exception cannotRead) when (FileSystemFailure.Is(cannotRead))
        {
            throw JournalAccessException.FileNotRead(location, cannotRead);
        }
    }

    /// <summary>
    /// Gives the file and the claim on the journal to what <paramref name="open"/> makes of them, and closes the file and lets go of
    /// the claim when that throws.
    /// </summary>
    private static JournalFile OwningOnSuccess(ClaimedFile claimed, Func<JournalFile> open)
    {
        var owned = false;
        try
        {
            var file = open();
            owned = true;
            return file;
        }
        finally
        {
            if (!owned)
            {
                claimed.Stream.Dispose();
                claimed.Claim.Dispose();
            }
        }
    }

    /// <summary>
    /// Folds the whole lines in the first <paramref name="length"/> bytes of a journal, and says how many bytes they take. A line is whole once its line feed is written, so
    /// what follows the last line feed is a final line that a killed process cut short, and is dropped.
    /// </summary>
    /// <remarks>
    /// Measured in the file's own bytes, so that a byte order mark, which the reader skips, is not cut from the last line, and so
    /// that the length can cut the file itself.
    /// </remarks>
    private static (JournalFold Fold, int WholeLength) ReadWholeLines(byte[] bytes, int length, string path)
    {
        var wholeLength = bytes.AsSpan(0, length).LastIndexOf(_lineFeed) + 1;
        using var reader = new StreamReader(new MemoryStream(bytes, 0, wholeLength), _encoding);
        return (Read(reader, path), wholeLength);
    }

    private static JournalFold Read(TextReader reader, string path)
    {
        var header = ReadEntry(reader.ReadLine()) as HeaderEntry
            ?? throw new JournalFormatException(path, "its first line is not a journal header.");
        if (header.Version != _version)
        {
            throw new JournalFormatException(
                path,
                $"it is in format version {header.Version}, which this Dagline cannot read.",
                header.Version);
        }

        return JournalFold.Of(header, Entries(reader, path, header.Version));
    }

    private static IEnumerable<JournalEntry> Entries(TextReader reader, string path, int version)
    {
        while (reader.ReadLine() is { } line)
        {
            yield return ReadEntry(line) ?? throw new JournalFormatException(path, "a line of it is not an entry.", version);
        }
    }

    private static JournalEntry? ReadEntry(string? line)
    {
        if (string.IsNullOrEmpty(line))
        {
            return null;
        }

        try
        {
            var entry = JsonSerializer.Deserialize(line, JournalJson.Default.JournalEntry);
            return entry is RunEndedEntry { IsOneARunRecords: false } ? null : entry;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>A journal's file, open, with the claim on the journal taken before it was opened.</summary>
    private readonly record struct ClaimedFile(FileStream Stream, JournalLock Claim);
}
