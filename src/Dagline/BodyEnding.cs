namespace Dagline;

/// <summary>
/// How a task's body ended: without a failure, or with an exception that escaped it. What that makes of the task is the task
/// instance's rule (<see cref="TaskInstance.Settle"/>), which weighs it against a reported failure and a stop.
/// </summary>
internal sealed record BodyEnding
{
    private BodyEnding()
    {
    }

    /// <summary>The body ended without a failure.</summary>
    public static BodyEnding Succeeded { get; } = new();

    /// <summary><see langword="true"/> when the body ended with an <see cref="OperationCanceledException"/>, whichever token caused it.</summary>
    public bool EndedByCancellation { get; private init; }

    /// <summary>The message that replaces the task's own when the ending is an unexpected failure, or <see langword="null"/> for none.</summary>
    public string? ReplacingMessage { get; private init; }

    /// <summary>
    /// The detail lines added after the task's own when <see cref="ReplacingMessage"/> replaces its message, already split, each one line.
    /// </summary>
    public IReadOnlyList<string> AddedDetail { get; private init; } = [];

    /// <summary>
    /// The body let an exception escape: the exception's message becomes the task's message, and its type, then each line of its
    /// stack trace, are added to the task's detail lines, if the task settles as an unexpected failure.
    /// </summary>
    /// <remarks>
    /// The exception is read here, once, before anything about the run changes, and not again when the task settles.
    /// A message that cannot be read is replaced by the name of the exception's type, and a stack trace that cannot be read is left out.
    /// </remarks>
    public static BodyEnding UnexpectedFailure(Exception exception)
    {
        var type = exception.GetType().ToString();

        return new()
        {
            EndedByCancellation = exception is OperationCanceledException,
            ReplacingMessage = Read(exception, static escaped => escaped.Message) ?? type,
            AddedDetail = Read(exception, static escaped => escaped.StackTrace) is { } trace ? [type, .. LineBreaks.Lines(trace)] : [type],
        };
    }

    /// <returns>What the member gave, or <see langword="null"/> when it gave nothing or threw.</returns>
    private static string? Read(Exception exception, Func<Exception, string?> member)
    {
        // Message and StackTrace are virtual, so reading one runs code of the consumer's exception type.
        // Whatever that code throws stops here: it must not cost the task its outcome, or the run would never end.
        try
        {
            return member(exception);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
