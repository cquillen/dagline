namespace Dagline.TestSupport;

/// <summary>
/// Rewrites the settle line of one task in a real journal file, so that a test can give it what a hand-edited journal could hold
/// there without knowing the line format: <c>JournalSettle.SetMembers(journalFile, "load", new() { ["failure"] = "Unexpected" })</c>.
/// </summary>
public static class JournalSettle
{
    /// <summary>
    /// Sets each member of <paramref name="members"/> to its text value on every settle line of the task at
    /// <paramref name="path"/> in the journal at <paramref name="journalFile"/>, exactly as given. The rest of the journal is left
    /// as it was. No run may hold the journal.
    /// </summary>
    /// <param name="journalFile">The full path of the journal file.</param>
    /// <param name="path">The task's path as text.</param>
    /// <param name="members">The members to set, by name as the line holds them.</param>
    public static void SetMembers(string journalFile, string path, IReadOnlyDictionary<string, string> members)
    {
        var settle = JournalLine.SettleOf(path);
        var lines = File.ReadAllText(journalFile).Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].Length > 0 && JournalLine.Of(lines[i]) == settle)
            {
                lines[i] = JournalLine.WithMembers(lines[i], members);
            }
        }

        File.WriteAllText(journalFile, string.Join('\n', lines));
    }
}
