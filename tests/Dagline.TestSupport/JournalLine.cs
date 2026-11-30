using System.Text.Json;
using System.Text.Json.Nodes;

namespace Dagline.TestSupport;

/// <summary>
/// What the shared test support reads from one line of a journal: the kind of its entry and, for an entry about one task, the
/// task's path. The only code outside the core that knows the journal's line format.
/// </summary>
/// <param name="Kind">The kind of the entry, as the line names it.</param>
/// <param name="Path">The task's path as text, or <see langword="null"/> for an entry about the whole journal or run.</param>
internal readonly record struct JournalLine(string Kind, string? Path)
{
    private const string _settle = "taskSettled";
    private const string _checkpointSave = "checkpointSaved";
    private const string _runEnd = "runEnded";
    private const string _runStart = "runStarted";
    private const string _start = "taskStarted";

    /// <summary>The line of the run's start.</summary>
    public static JournalLine RunStart { get; } = new(_runStart, null);

    /// <summary>The line of the run's end.</summary>
    public static JournalLine RunEnd { get; } = new(_runEnd, null);

    /// <summary>The line of the start of the task at <paramref name="path"/>.</summary>
    public static JournalLine StartOf(string path) => new(_start, path);

    /// <summary>The line of the settle of the task at <paramref name="path"/>.</summary>
    public static JournalLine SettleOf(string path) => new(_settle, path);

    /// <summary>The line of a checkpoint save of the task at <paramref name="path"/>.</summary>
    public static JournalLine CheckpointSaveOf(string path) => new(_checkpointSave, path);

    /// <summary>Reads one whole line of a journal, without its line feed.</summary>
    /// <exception cref="JsonException">The line is not a JSON object.</exception>
    public static JournalLine Of(string line)
    {
        using var entry = JsonDocument.Parse(line);
        var root = entry.RootElement;
        var path = root.TryGetProperty("path", out var element) ? element.GetString() : null;
        return new JournalLine(root.GetProperty("entry").GetString()!, path);
    }

    /// <summary>
    /// The names of the members of one whole line of a journal, without its line feed, in the order the line holds them, the
    /// <c>entry</c> that names its kind included.
    /// </summary>
    /// <exception cref="JsonException">The line is not a JSON object.</exception>
    public static IReadOnlyList<string> FieldsOf(string line)
    {
        using var entry = JsonDocument.Parse(line);
        return [.. entry.RootElement.EnumerateObject().Select(member => member.Name)];
    }

    /// <summary>
    /// The line <paramref name="line"/> with each member of <paramref name="members"/> set to its text value, added when the line
    /// does not hold it.
    /// </summary>
    /// <exception cref="JsonException">The line is not a JSON object.</exception>
    public static string WithMembers(string line, IReadOnlyDictionary<string, string> members)
    {
        var entry = JsonNode.Parse(line)!.AsObject();
        foreach (var (name, value) in members)
        {
            entry[name] = value;
        }

        return entry.ToJsonString();
    }

    /// <summary>
    /// Rewrites every line of the journal at <paramref name="journalFile"/>, the empty one after its last line feed included, as
    /// <paramref name="rewrite"/> gives it from the line and its index. No run may hold the journal.
    /// </summary>
    /// <param name="journalFile">The full path of the journal file.</param>
    /// <param name="rewrite">The line to write in place of each line, given that line, without its line feed, and its index.</param>
    public static void RewriteEach(string journalFile, Func<string, int, string> rewrite)
    {
        var lines = File.ReadAllText(journalFile).Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            lines[i] = rewrite(lines[i], i);
        }

        File.WriteAllText(journalFile, string.Join('\n', lines));
    }

    /// <summary>
    /// The entry in words, free of the line format: <c>header</c>, <c>run started</c>, <c>started load</c>, <c>settled load</c>,
    /// <c>set aside load</c>, <c>checkpoint saved load</c>, <c>checkpoint cleared load</c> or <c>run ended</c>. A kind this does
    /// not know is written as the line names it, then the path if there is one.
    /// </summary>
    public string Describe() => Kind switch
    {
        "header" => "header",
        _runStart => "run started",
        _start => $"started {Path}",
        _settle => $"settled {Path}",
        "setAside" => $"set aside {Path}",
        _checkpointSave => $"checkpoint saved {Path}",
        "checkpointCleared" => $"checkpoint cleared {Path}",
        _runEnd => "run ended",
        _ => Path is null ? Kind : $"{Kind} {Path}",
    };
}
