namespace AutoDev.Contracts.Coordination;

/// <summary>
/// Input of <c>ReleaseRepoLease</c> and the coordinator's <c>Release{leaseId, keepSoftClaim}</c> signal
/// (spec Sections 4.2 and 10.2). An open PR keeps a soft path claim on its scope paths.
/// </summary>
public sealed record LeaseRelease(string CoordinatorId, string LeaseId, bool KeepSoftClaim);
