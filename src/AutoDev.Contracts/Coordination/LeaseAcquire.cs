namespace AutoDev.Contracts.Coordination;

/// <summary>The coordinator's <c>Acquire{caseWorkflowId, leaseId, paths}</c> signal; also a queue entry.</summary>
public sealed record LeaseAcquire(string CaseWorkflowId, string LeaseId, IReadOnlyList<string> Paths, DateTimeOffset RequestedAt);
