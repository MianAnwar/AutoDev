using System.Diagnostics.CodeAnalysis;
using AutoDev.Contracts.Model;

namespace AutoDev.Contracts;

/// <summary>
/// Deterministic workflow IDs (spec Sections 4.2 and 10.4). A re-run increments the attempt or version and never
/// reuses an ID; an infrastructure re-run after Parked appends <c>.r{m}</c> and does not count toward the attempt bound.
/// </summary>
public static class WorkflowIds
{
    /// <summary><c>case/{caseId}</c>, started with <c>WorkflowIdReusePolicy.RejectDuplicate</c>.</summary>
    public static string Case(string caseId) => $"case/{Identifiers.RequireCaseId(caseId)}";

    /// <summary><c>case/{caseId}/{phase}/a{n}</c>, or <c>v{n}</c> for plans; <c>a{k}.r{m}</c> for infrastructure re-runs.</summary>
    public static string Phase(string caseId, PhaseKind phase, int attempt, int infraRerun = 0) =>
        $"case/{Identifiers.RequireCaseId(caseId)}/{phase.Slug()}/{AttemptLabel(phase, attempt, infraRerun)}";

    /// <summary>The attempt label: <c>a{n}</c>, <c>v{n}</c>, or <c>a{k}.r{m}</c>.</summary>
    public static string AttemptLabel(PhaseKind phase, int attempt, int infraRerun = 0)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(attempt, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(infraRerun);
        return infraRerun == 0 ? $"{phase.AttemptPrefix()}{attempt}" : $"{phase.AttemptPrefix()}{attempt}.r{infraRerun}";
    }

    /// <summary><c>case/{caseId}/learn/a1</c> (<c>ParentClosePolicy.Abandon</c>).</summary>
    public static string Learning(string caseId) => Phase(caseId, PhaseKind.Learn, 1);

    /// <summary><c>case/{caseId}/gate/{n}</c>; <paramref name="gateNumber"/> counts gates per case from 1.</summary>
    public static string Gate(string caseId, int gateNumber)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(gateNumber, 1);
        return $"case/{Identifiers.RequireCaseId(caseId)}/gate/{gateNumber}";
    }

    /// <summary><c>repo/{owner}/{name}</c>, the entity workflow per repo.</summary>
    public static string RepoCoordinator(RepoId repo) => $"repo/{repo.Owner}/{repo.Name}";

    /// <summary>Extracts the case ID from any <c>case/...</c> workflow ID.</summary>
    public static bool TryParseCaseId(string? workflowId, [NotNullWhen(true)] out string? caseId)
    {
        caseId = null;
        if (workflowId is null || !workflowId.StartsWith("case/", StringComparison.Ordinal)) return false;
        int end = workflowId.IndexOf('/', 5);
        string candidate = end < 0 ? workflowId[5..] : workflowId[5..end];
        if (!Identifiers.IsCaseId(candidate)) return false;
        caseId = candidate;
        return true;
    }

    /// <summary>
    /// Temporal Schedule IDs for the operations workflows (Section 4.2). The spec names the workflows, not the schedule
    /// IDs; these are the AutoDev convention.
    /// </summary>
    public static class Schedules
    {
        public const string OpsSweeper = "autodev-ops-sweeper";
        public const string SyntheticProbe = "autodev-synthetic-probe";
        public const string OutcomeSweep = "autodev-outcome-sweep";
        public const string OutboundPhiSweep = "autodev-outbound-phi-sweep";
        public const string Retention = "autodev-retention";

        /// <summary>One cost reconciliation schedule per tenant.</summary>
        public static string CostReconciliation(string tenant) => $"autodev-cost-reconciliation-{tenant}";
    }
}
