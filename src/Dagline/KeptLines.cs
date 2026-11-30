namespace Dagline;

/// <summary>
/// A task's warnings, or its detail lines, as the run keeps them: the first <see cref="Kept"/>, each one line, and a count of
/// those beyond them. The one home of the rule that keeps the first lines of a kind and counts the rest.
/// </summary>
/// <param name="Lines">The lines kept, in the order they were added: never more than <see cref="Kept"/>.</param>
/// <param name="Omitted">How many lines were added beyond those kept, and so only counted.</param>
internal readonly record struct KeptLines(IReadOnlyList<string> Lines, int Omitted)
{
    /// <summary>How many warnings, and separately how many detail lines, are kept for one task. The rest are counted.</summary>
    public const int Kept = 100;

    /// <summary>No lines kept and none counted.</summary>
    public static KeptLines None { get; } = new([], 0);

    /// <summary>How many lines were added: those kept and those only counted.</summary>
    public int Count => Lines.Count + Omitted;

    /// <summary>Whether as many lines are kept as ever will be, so that any more are only counted.</summary>
    public bool IsFull => !HasRoom(Lines.Count);

    /// <summary>Whether one more line is kept, when <paramref name="keptSoFar"/> already are.</summary>
    public static bool HasRoom(int keptSoFar) => keptSoFar < Kept;

    /// <summary>How many of <paramref name="adding"/> lines are kept, when <paramref name="keptSoFar"/> already are.</summary>
    public static int HowManyFit(int keptSoFar, int adding) => Math.Min(adding, Kept - keptSoFar);

    /// <summary>These lines with <paramref name="lines"/> added after them, as many as fit, and the rest counted.</summary>
    /// <param name="lines">Lines already split, each one line.</param>
    public KeptLines With(IReadOnlyList<string> lines)
    {
        if (lines.Count == 0)
        {
            return this;
        }

        var fit = HowManyFit(Lines.Count, lines.Count);
        if (fit == 0)
        {
            return WithMoreOmitted(lines.Count);
        }

        var kept = KeptWithRoomFor(fit);
        for (var i = 0; i < fit; i++)
        {
            kept[Lines.Count + i] = lines[i];
        }

        return new(kept, Omitted + lines.Count - fit);
    }

    /// <summary>These lines with <paramref name="line"/> added after them when it fits, and otherwise counted.</summary>
    /// <param name="line">A line already made one line.</param>
    public KeptLines With(string line)
    {
        if (IsFull)
        {
            return WithMoreOmitted(1);
        }

        var kept = KeptWithRoomFor(1);
        kept[^1] = line;
        return new(kept, Omitted);
    }

    /// <summary>These lines with <paramref name="more"/> lines more counted beyond those kept.</summary>
    public KeptLines WithMoreOmitted(int more) => this with { Omitted = Omitted + more };

    // Sized exactly, since a task's kept lines are held for the rest of the run.
    private string[] KeptWithRoomFor(int adding)
    {
        var kept = new string[Lines.Count + adding];
        for (var i = 0; i < Lines.Count; i++)
        {
            kept[i] = Lines[i];
        }

        return kept;
    }
}
