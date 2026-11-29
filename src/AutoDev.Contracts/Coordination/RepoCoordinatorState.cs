namespace AutoDev.Contracts.Coordination;

/// <summary>
/// <c>RepoCoordinatorWorkflow</c> run input, carried across continue-as-new every 500 leases (spec Section 4.2):
/// leases, the wait queue and soft claims. Leases and claims whose holder closed are freed.
/// </summary>
public sealed record RepoCoordinatorState(
    RepoId Repo,
    IReadOnlyList<LeaseRecord> Leases,
    IReadOnlyList<LeaseAcquire> Queue,
    IReadOnlyList<SoftClaim> Claims,
    int GrantsThisRun = 0,
    int SchemaVersion = 1)
{
    /// <summary>At most 3 concurrent write leases per repo (Section 10.2).</summary>
    public const int MaxConcurrentLeases = 3;

    /// <summary>Continue-as-new after this many grants.</summary>
    public const int ContinueAsNewAfterGrants = 500;

    /// <summary>Lease TTL.</summary>
    public static readonly TimeSpan LeaseTtl = TimeSpan.FromHours(6);

    /// <summary>Renewal period of the holder's coroutine.</summary>
    public static readonly TimeSpan RenewEvery = TimeSpan.FromMinutes(30);

    /// <summary>An empty coordinator for <paramref name="repo"/>.</summary>
    public static RepoCoordinatorState Empty(RepoId repo) => new(repo, [], [], []);
}
