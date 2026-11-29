namespace AutoDev.Contracts.Coordination;

/// <summary>
/// Input of <c>RequestRepoLease</c> (on <c>autodev.integrations</c>), which signal-with-starts
/// <c>RepoCoordinatorWorkflow</c> with <c>Acquire</c> (spec Sections 4.2 and 10.2).
/// </summary>
/// <param name="CoordinatorId"><c>repo/{owner}/{name}</c>.</param>
/// <param name="LeaseId"><c>{caseId}:{attempt}</c>.</param>
/// <param name="Paths">The scope paths; leases with overlapping path sets never coexist.</param>
public sealed record LeaseRequest(string CoordinatorId, RepoId Repo, string CaseWorkflowId, string LeaseId, IReadOnlyList<string> Paths, DateTimeOffset RequestedAt);
