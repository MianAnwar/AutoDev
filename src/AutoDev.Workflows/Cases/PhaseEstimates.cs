using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Model;

namespace AutoDev.Workflows.Cases;

/// <summary>
/// The next-step estimate for the projected-spend check (spec Section 10.10): the per-run dollar caps of Section 5.5
/// and the step ceilings of Section 5.2. Deterministic, so the check needs no activity.
/// </summary>
public static class PhaseEstimates
{
    /// <summary>The worst-case spend of the next run of <paramref name="phase"/>.</summary>
    public static decimal For(PhaseKind phase, InvestigationMode? mode) => phase switch
    {
        PhaseKind.Investigate when mode == InvestigationMode.Feature => Agent(AgentKind.ImpactAnalyst),
        PhaseKind.Investigate => Agent(AgentKind.Investigator) + Agent(AgentKind.Reproducer) + Step(LlmStepIds.DiagnosisSynthesizer),
        // One plan plus one revision after a blocking critique.
        PhaseKind.Plan => 2 * (Step(LlmStepIds.SolutionPlanner) + Step(LlmStepIds.PlanCritic)),
        PhaseKind.Implement => Agent(AgentKind.Implementer),
        PhaseKind.Verify => Step(LlmStepIds.ChangeReviewer),
        PhaseKind.Publish => Step(LlmStepIds.PrNarrator),
        PhaseKind.Intake => Step(LlmStepIds.ContentSafetyScreen) + Step(LlmStepIds.IntakeTriage) + Step(LlmStepIds.DuplicateJudge),
        _ => Step(LlmStepIds.RetrospectiveAnalyst),
    };

    private static decimal Agent(AgentKind agent) => AgentCatalog.Get(agent).Budget.Usd;

    private static decimal Step(string step) => LlmStepCatalog.Get(step).UsdCeiling;
}
