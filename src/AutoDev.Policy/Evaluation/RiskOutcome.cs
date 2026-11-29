using AutoDev.Contracts.Model;

namespace AutoDev.Policy.Evaluation;

/// <summary>The computed tier with its approvals, caps and scope findings (spec Section 8.4).</summary>
public sealed record RiskOutcome(
    RiskTier Tier,
    ChangeClass Class,
    ApprovalRequirement Approvals,
    decimal CaseCapUsd,
    int DiffLineCap,
    IReadOnlyList<string> ProtectedPathHits,
    IReadOnlyList<string> OutOfScopePaths,
    bool ExceedsApprovedTier,
    bool ExceedsLineCap,
    bool UnlistedContractChange);
