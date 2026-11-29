using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Catalog;

/// <summary>The Section 5.2 step table. Lanes follow Section 10.3; <c>ci-triage</c> and <c>retrospective-analyst</c> are not listed there and run in P1.</summary>
public static class LlmStepCatalog
{
    private static readonly IReadOnlyDictionary<string, LlmStepDefinition> Steps = new LlmStepDefinition[]
    {
        new(LlmStepIds.ContentSafetyScreen, Effort.Low, 4_000, TimeSpan.FromSeconds(30), 0.12m, LlmLane.P0,
            [ArtifactTypes.IntakeSafetyFlags, ArtifactTypes.IntakeQuarantine]),
        new(LlmStepIds.IntakeTriage, Effort.Low, 16_000, TimeSpan.FromSeconds(60), 0.40m, LlmLane.P0,
            [ArtifactTypes.IntakeCaseBrief, ArtifactTypes.IntakeQuestions]),
        new(LlmStepIds.DuplicateJudge, Effort.Low, 8_000, TimeSpan.FromSeconds(30), 0.20m, LlmLane.P0, [ArtifactTypes.IntakeDuplicateVerdict]),
        new(LlmStepIds.DiagnosisSynthesizer, Effort.High, 32_000, TimeSpan.FromMinutes(5), 0.80m, LlmLane.P1, [ArtifactTypes.DiagnosisReport]),
        new(LlmStepIds.SolutionPlanner, Effort.High, 32_000, TimeSpan.FromMinutes(5), 0.80m, LlmLane.P1, [ArtifactTypes.PlanOptions]),
        new(LlmStepIds.PlanCritic, Effort.High, 16_000, TimeSpan.FromMinutes(3), 0.40m, LlmLane.P1, [ArtifactTypes.PlanCritique]),
        new(LlmStepIds.ChangeReviewer, Effort.High, 16_000, TimeSpan.FromMinutes(3), 0.60m, LlmLane.P1, [ArtifactTypes.ReviewFindings]),
        new(LlmStepIds.CiTriage, Effort.Medium, 8_000, TimeSpan.FromSeconds(60), 0.25m, LlmLane.P1, [ArtifactTypes.CiTriage]),
        new(LlmStepIds.PrNarrator, Effort.Low, 8_000, TimeSpan.FromSeconds(60), 0.20m, LlmLane.P1, [ArtifactTypes.PrNarrative]),
        new(LlmStepIds.RetrospectiveAnalyst, Effort.Medium, 16_000, TimeSpan.FromMinutes(3), 0.40m, LlmLane.P1,
            [ArtifactTypes.LearningRetro, ArtifactTypes.EvalCandidate]),
    }.ToDictionary(s => s.Id, StringComparer.Ordinal);

    /// <summary>Every step.</summary>
    public static IReadOnlyCollection<LlmStepDefinition> All => Steps.Values.ToList();

    /// <summary>The definition of <paramref name="stepId"/>.</summary>
    public static LlmStepDefinition Get(string stepId) =>
        Steps.TryGetValue(stepId, out LlmStepDefinition? step) ? step : throw new ArgumentException($"Unknown step {stepId}", nameof(stepId));
}
