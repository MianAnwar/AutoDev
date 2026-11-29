namespace AutoDev.Activities.Integrations.Chat;

/// <summary>One plan option as shown on a card (allowlisted fields of <c>plan.options</c>, spec Section 5.2).</summary>
public sealed record ProposalOption(string Id, string Title, IReadOnlyList<string> ScopePaths, int EstimatedLines, int TestCount, IReadOnlyList<string> NewDependencies);

/// <summary>The card-facing part of <c>proposal.package</c> written by <c>RenderProposal</c>.</summary>
public sealed record ProposalSummary(
    string CaseId,
    int PlanVersion,
    string PlanSha256,
    string? Recommended,
    string? Tier,
    decimal EstimateUsd,
    IReadOnlyList<ProposalOption> Options,
    IReadOnlyList<string> BlockingFindings,
    int AdvisoryCount);
