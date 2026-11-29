using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Phases;

/// <summary>
/// Every phase is <c>PhaseOutput RunAsync(PhaseInput)</c> (spec Section 4.7): sha256-addressed inputs, the config
/// snapshot (prompt and schema versions, model, effort, tool policy, budgets, sandbox image digest), the repo pin, the
/// budget and the reason. Re-runs reproduce their inputs exactly.
/// </summary>
/// <param name="CaseOpenedAt">When the case was received (artifact path <c>{yyyy}/{mm}</c>).</param>
/// <param name="Repo">Null for Intake, which runs before a repo is pinned.</param>
/// <param name="Reason">A stable code such as <c>first</c>, <c>retry</c>, <c>rerun_operator</c>, <c>replan</c>.</param>
/// <param name="InfraRerun">The <c>.r{m}</c> suffix of an infrastructure re-run after Parked (0 when none).</param>
public sealed record PhaseInput(
    string Tenant,
    string CaseId,
    DateTimeOffset CaseOpenedAt,
    PhaseKind Phase,
    int Attempt,
    IReadOnlyList<ArtifactRef> Inputs,
    ArtifactRef ConfigSnapshot,
    RepoPin? Repo,
    PhaseBudget Budget,
    string Reason,
    PhaseParameters? Parameters = null,
    int InfraRerun = 0,
    int SchemaVersion = 1)
{
    /// <summary><c>a{n}</c>, <c>v{n}</c> or <c>a{k}.r{m}</c>.</summary>
    public string AttemptLabel() => WorkflowIds.AttemptLabel(Phase, Attempt, InfraRerun);

    /// <summary>The child workflow ID <c>case/{caseId}/{phase}/{attemptLabel}</c>.</summary>
    public string WorkflowId() => WorkflowIds.Phase(CaseId, Phase, Attempt, InfraRerun);

    /// <summary>Where this attempt's artifacts go.</summary>
    public ArtifactScope Scope() => ArtifactScope.ForPhase(Tenant, CaseId, CaseOpenedAt, Phase, AttemptLabel());

    /// <summary>The parameters, or empty ones.</summary>
    public PhaseParameters Params() => Parameters ?? new PhaseParameters();
}
