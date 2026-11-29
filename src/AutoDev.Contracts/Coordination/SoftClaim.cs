namespace AutoDev.Contracts.Coordination;

/// <summary>A soft path claim kept after the PR opens, until it closes (spec Section 10.2). Overlaps show on approval cards.</summary>
public sealed record SoftClaim(string CaseWorkflowId, IReadOnlyList<string> Paths, PrRef? Pr, DateTimeOffset ClaimedAt);
