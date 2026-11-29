namespace AutoDev.Contracts.Catalog;

/// <summary>The ten single-call LLM steps (spec Section 5.2), all run by <c>RunLlmStep</c> on <c>autodev.llm</c>.</summary>
public static class LlmStepIds
{
    public const string ContentSafetyScreen = "content-safety-screen";
    public const string IntakeTriage = "intake-triage";
    public const string DuplicateJudge = "duplicate-judge";
    public const string DiagnosisSynthesizer = "diagnosis-synthesizer";
    public const string SolutionPlanner = "solution-planner";
    public const string PlanCritic = "plan-critic";
    public const string ChangeReviewer = "change-reviewer";
    public const string CiTriage = "ci-triage";
    public const string PrNarrator = "pr-narrator";
    public const string RetrospectiveAnalyst = "retrospective-analyst";
}
