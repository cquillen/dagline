namespace Dagline;

/// <summary>
/// The base of every exception for a failure Dagline detects: a graph that cannot be built, options that cannot run it, or a
/// journal that cannot be opened, read or written. Catch it to handle any of them in one place.
/// </summary>
/// <remarks>
/// <para>
/// A mistake in how a member is called throws the standard .NET exception for that mistake and not this type: an
/// <see cref="ArgumentException"/> (or <see cref="ArgumentNullException"/> or <see cref="ArgumentOutOfRangeException"/>) for a
/// wrong argument, an <see cref="InvalidOperationException"/> for a call made at the wrong time, a <see cref="FormatException"/>
/// for text that cannot be parsed, and a <see cref="KeyNotFoundException"/> for a path or name that is not there.
/// </para>
/// <para>
/// <see cref="ReportedFailureException"/> is not one either: it is a task's own signal that it failed, thrown from its body and
/// caught by the run, which records the reported failure. Nor is the clock guard's exception in <c>Dagline.Testing</c>, which
/// flags a mistake in a test. An exception that escapes a task body is never thrown at the app.
/// </para>
/// </remarks>
public class DaglineException : Exception
{
    /// <summary>Creates an exception with a default message.</summary>
    public DaglineException()
    {
    }

    /// <summary>Creates an exception with a message.</summary>
    /// <param name="message">What went wrong.</param>
    public DaglineException(string message)
        : base(message)
    {
    }

    /// <summary>Creates an exception with a message and the exception that caused it.</summary>
    /// <param name="message">What went wrong.</param>
    /// <param name="innerException">The exception that caused this one.</param>
    public DaglineException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
