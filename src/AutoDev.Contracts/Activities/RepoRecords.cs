// Request and response records of IRepoActivities: base drift and lease validity (spec Sections 4.6 and 10.2).
namespace AutoDev.Contracts.Activities;

/// <summary>Input of <c>CheckBaseDrift</c>: has the base branch changed any scoped file since the pin?</summary>
public sealed record DriftCheckRequest(RepoPin Pin, IReadOnlyList<string> ScopePaths);

/// <summary>Result of <c>CheckBaseDrift</c>. Drift on scoped files withdraws the gate or approval and re-plans from <paramref name="NewPin"/>.</summary>
public sealed record DriftResult(bool Drifted, string CurrentHeadSha, IReadOnlyList<string> ChangedScopedPaths, RepoPin? NewPin = null);

/// <summary>Input of <c>CheckRepoLease</c>: the lease validity check before each push (Section 10.2).</summary>
public sealed record LeaseValidityRequest(string CoordinatorId, string LeaseId, string LeaseToken);

/// <summary>Result of <c>CheckRepoLease</c>.</summary>
/// <param name="ReasonCode">When invalid: <c>expired</c>, <c>revoked</c>, <c>unknown</c> or <c>token_mismatch</c>.</param>
public sealed record LeaseValidity(bool Valid, string? ReasonCode = null);
