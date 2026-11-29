namespace Dagline;

/// <summary>A task's progress as read at one instant, with the version of its sample it was read at.</summary>
internal readonly record struct ProgressSample(int Version, string? StatusText, long? Count, long? Total);
