using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Temporal;
using AutoDev.Workflows.Tests.Support;
using Temporalio.Exceptions;

namespace AutoDev.Workflows.Tests.PhaseRuns;

/// <summary>
/// <c>content-safety-screen</c> answers shaped like the step processor's outputs (spec Section 5.2, review finding HYG-4): the
/// flags, an optional quarantine, and one <c>intake.screened</c> per <c>intake.redacted</c> input.
/// </summary>
internal static class Screens
{
    public static ArtifactRef NewRef(string type) => TestData.Ref(type, $"{type}-{Guid.NewGuid():N}");

    /// <summary>A screen that ran; <paramref name="screened"/> overrides the number of screened texts it wrote.</summary>
    public static Task<LlmStepResult> Written(LlmStepInput input, bool flags = true, bool quarantine = false, int? screened = null)
    {
        int count = screened ?? input.Inputs.Count(i => i.Type == ArtifactTypes.IntakeRedacted);
        var secondary = new List<ArtifactRef>();
        if (quarantine) secondary.Add(NewRef(ArtifactTypes.IntakeQuarantine));
        for (int i = 0; i < count; i++) secondary.Add(NewRef(ArtifactTypes.IntakeScreened));
        return Task.FromResult(new LlmStepResult(LlmStepStatus.Ok, flags ? NewRef(ArtifactTypes.IntakeSafetyFlags) : null, secondary, 0.01m, 0));
    }

    /// <summary>A refused screen: its output is the restricted <c>llm.exchange</c> record.</summary>
    public static Task<LlmStepResult> Refused(LlmStepInput _) =>
        Task.FromResult(new LlmStepResult(LlmStepStatus.Refused, NewRef(ArtifactTypes.LlmExchange), [], 0.01m, 0, RefusalCategory: "cyber"));

    /// <summary>A screen whose output failed validation twice (non-retryable).</summary>
    public static Task<LlmStepResult> SchemaInvalid(LlmStepInput _) =>
        Task.FromException<LlmStepResult>(new ApplicationFailureException("Step output failed validation", errorType: ErrorTypes.SchemaInvalid, nonRetryable: true));

    /// <summary>Answers <c>content-safety-screen</c> with <paramref name="screen"/>; every other step is the fake's.</summary>
    public static PhaseAnswers Screen(this PhaseAnswers answers, Func<LlmStepInput, Task<LlmStepResult>> screen) =>
        answers.On<LlmStepInput, LlmStepResult>(ActivityNames.RunLlmStep, i => i.Step == LlmStepIds.ContentSafetyScreen ? screen(i) : null);

    /// <summary>Answers the facts of <c>intake.safety_flags</c>; every other artifact is the fake's.</summary>
    public static PhaseAnswers Flags(this PhaseAnswers answers, bool injection = false, int riskDelta = 0) =>
        answers.On<ArtifactFactsRequest, ArtifactFacts>(ActivityNames.ReadArtifactFacts, r => r.Artifact.Type != ArtifactTypes.IntakeSafetyFlags ? null
            : Task.FromResult(new ArtifactFacts(new Dictionary<string, string>
            {
                // The intake.safety_flags schema's field names (Section 5.2).
                ["injection"] = injection ? "true" : "false",
                ["riskDelta"] = riskDelta.ToString(System.Globalization.CultureInfo.InvariantCulture),
            }, [], [], [])));

    /// <summary>The steps run so far, in order.</summary>
    public static IReadOnlyList<LlmStepInput> Steps(this Scenario scenario) => scenario.Inputs<LlmStepInput>(nameof(FakeActivities.RunLlmStepAsync));

    /// <summary>The inputs of the only run of <paramref name="step"/>.</summary>
    public static IReadOnlyList<ArtifactRef> InputsOf(this Scenario scenario, string step) => Assert.Single(scenario.Steps(), s => s.Step == step).Inputs;
}
