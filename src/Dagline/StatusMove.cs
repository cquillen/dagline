namespace Dagline;

/// <summary>A move of one task's status, which the counts it is in follow.</summary>
/// <param name="From">The status the task moved from.</param>
/// <param name="To">The status the task moved to.</param>
internal readonly record struct StatusMove(NodeStatus From, NodeStatus To);
