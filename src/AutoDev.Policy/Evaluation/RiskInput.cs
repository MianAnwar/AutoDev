using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Model;

namespace AutoDev.Policy.Evaluation;

/// <summary>
/// The facts the risk tier is computed from (spec Section 8.4): the file set against the risk map, kind and size, new
/// dependencies, contract changes and guardrail flags. For a changeset, the approved tier and scope are compared too.
/// </summary>
/// <param name="Paths">Plan scope paths (explicit files or globs) or the changed paths of the diff.</param>
public sealed record RiskInput(string Repo, RiskSubject Subject, CaseKind Kind, IReadOnlyList<string> Paths, int Lines)
{
    public IReadOnlyList<string> NewDependencies { get; init; } = [];

    public bool BreakingContract { get; init; }

    public bool UnlistedContractChange { get; init; }

    public bool InjectionFlagged { get; init; }

    public bool SecuritySensitive { get; init; }

    /// <summary>Changeset paths whose added lines log; logging in files tagged <c>phi</c> or <c>pii</c> is at least Medium.</summary>
    public IReadOnlyList<string> LoggingPaths { get; init; } = [];

    public RiskTier? ApprovedTier { get; init; }

    public IReadOnlyList<string>? ApprovedScope { get; init; }

    public int? EstimatedLines { get; init; }
}
