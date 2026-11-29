namespace AutoDev.Contracts.Coordination;

/// <summary>The coordinator's <c>GetLeases</c> query result: leases, queue and soft claims.</summary>
public sealed record RepoLeaseView(RepoId Repo, IReadOnlyList<LeaseRecord> Leases, IReadOnlyList<LeaseAcquire> Queue, IReadOnlyList<SoftClaim> Claims);
