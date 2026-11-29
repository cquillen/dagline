namespace Dagline;

/// <summary>
/// What a running task reports that only the latest value of matters (ADR 0015): its progress, and how many warnings and detail
/// lines it added beyond those kept. The task overwrites it from any of its threads, and whoever builds a snapshot reads it: the
/// loop as it publishes an event, and a reader of the run's current snapshot.
/// </summary>
/// <remarks>
/// <para>
/// It also decides, on the task's side, which warnings and detail lines are kept: the first <see cref="Kept"/> of each are posted
/// to the run as inputs, and the rest are only counted here, so a task that finds three thousand problems never floods the inbox.
/// The first count beyond the kept since the loop last took the counts asks for one input more, which tells the run only that the
/// counts changed, so that the current snapshot shows them without waiting for another report: one for each take, however many
/// the task counts in between.
/// </para>
/// <para>
/// A lock of its own, which nothing holds for long, keeps a count from being read with another report's total and keeps the task
/// safe from several threads. A version lets a sampler skip a task that has reported nothing since it last read. Once frozen, when
/// its task settles or is let go of, nothing changes it: every later reader sees what the loop read as the task settled.
/// </para>
/// </remarks>
internal sealed class TaskSample
{
    /// <summary>How many warnings, and separately how many detail lines, are kept for one task: <see cref="KeptLines.Kept"/>.</summary>
    public const int Kept = KeptLines.Kept;

    private readonly Lock _gate = new();
    private string? _statusText;
    private long? _count;
    private long? _total;
    private int _warningsKept;
    private int _detailKept;
    private int _warningsBeyondKept;
    private int _detailBeyondKept;
    private int _version;
    private bool _countsUntaken;
    private bool _frozen;

    /// <summary>Changes each time the progress changes, so that a sampler that has read this version can skip the task.</summary>
    public int Version => Volatile.Read(ref _version);

    /// <summary>Sets the status text, as given, or clears it when the text is empty.</summary>
    public void SetStatusText(string? text)
    {
        lock (_gate)
        {
            if (_frozen)
            {
                return;
            }

            _statusText = string.IsNullOrEmpty(text) ? null : text;
            _version++;
        }
    }

    /// <summary>Sets the count, and the total it counts towards.</summary>
    public void SetCount(long current, long? total)
    {
        lock (_gate)
        {
            if (_frozen)
            {
                return;
            }

            _count = current;
            _total = total;
            _version++;
        }
    }

    /// <summary>Whether a warning being added is one of those kept, and so is to be posted. One beyond them is counted here.</summary>
    /// <param name="countsChanged">
    /// Whether the warning is the first counted beyond the kept since the loop last took the counts, so that the run is to be told
    /// the counts changed.
    /// </param>
    public bool KeepWarning(out bool countsChanged)
    {
        lock (_gate)
        {
            countsChanged = false;
            if (_frozen)
            {
                return false;
            }

            if (KeptLines.HowManyFit(_warningsKept, 1) == 1)
            {
                _warningsKept++;
                return true;
            }

            _warningsBeyondKept++;
            countsChanged = MarkCountsUntaken();
            return false;
        }
    }

    /// <summary>How many of <paramref name="lines"/> detail lines being added are kept, and so are to be posted. The rest are counted here.</summary>
    /// <param name="lines">How many lines are being added.</param>
    /// <param name="countsChanged">
    /// Whether a line is the first counted beyond the kept since the loop last took the counts, so that the run is to be told the
    /// counts changed.
    /// </param>
    public int KeepDetail(int lines, out bool countsChanged)
    {
        lock (_gate)
        {
            countsChanged = false;
            if (_frozen)
            {
                return 0;
            }

            var kept = KeptLines.HowManyFit(_detailKept, lines);
            _detailKept += kept;
            if (lines > kept)
            {
                _detailBeyondKept += lines - kept;
                countsChanged = MarkCountsUntaken();
            }

            return kept;
        }
    }

    /// <summary>
    /// How many warnings, and how many detail lines, the task has added beyond those kept, in all: each total, not what was added
    /// since the last take. A count the task adds from now on asks again for the run to be told.
    /// </summary>
    /// <remarks>
    /// The flag is cleared under the lock a count is made under, before the counts are read, so a count made at once is either in
    /// what this reads or asks for the run to be told again: none is left unshown. With nothing counted since the last take, it
    /// takes no lock, since the loop takes the counts of every running task at every event.
    /// </remarks>
    public CountsBeyondKept TakeCountsBeyondKept()
    {
        if (Volatile.Read(ref _countsUntaken))
        {
            lock (_gate)
            {
                _countsUntaken = false;
            }
        }

        return new CountsBeyondKept(Volatile.Read(ref _warningsBeyondKept), Volatile.Read(ref _detailBeyondKept));
    }

    /// <summary>The progress as it is now, read whole.</summary>
    public ProgressSample Read()
    {
        lock (_gate)
        {
            return new ProgressSample(_version, _statusText, _count, _total);
        }
    }

    /// <summary>Freezes the sample, so that nothing the task reports from now on changes it, and reads its progress whole.</summary>
    public ProgressSample Freeze()
    {
        lock (_gate)
        {
            _frozen = true;
            return new ProgressSample(_version, _statusText, _count, _total);
        }
    }

    /// <summary>Marks a count beyond the kept as not yet taken, under the lock, and says whether it is the first since the last take.</summary>
    private bool MarkCountsUntaken()
    {
        if (_countsUntaken)
        {
            return false;
        }

        Volatile.Write(ref _countsUntaken, true);
        return true;
    }
}

/// <summary>A task's progress as read at one instant, with the version of its sample it was read at.</summary>
internal readonly record struct ProgressSample(int Version, string? StatusText, long? Count, long? Total);

/// <summary>How many warnings, and how many detail lines, a task has added beyond those kept, in all.</summary>
internal readonly record struct CountsBeyondKept(int Warnings, int Detail);
