using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Phases;
using AutoDev.Workflows.Phases;
using AutoDev.Workflows.Tests.Support;

namespace AutoDev.Workflows.Tests.PhaseRuns;

/// <summary>
/// Human guidance after intake (gate comments, operator guidance) is screened before a model reads it, and the screen fails
/// closed (spec Sections 5.2 and 6.4; review findings HYG-3 and HYG-4): the planner and the investigating agent get only the
/// screened text and the flags, never the redacted text nor a refused screen's <c>llm.exchange</c>.
/// </summary>
public sealed class GuidanceScreenTests
{
    private static readonly string[] HumanTypes = [ArtifactTypes.IntakeRedacted, ArtifactTypes.LlmExchange];

    private static async Task<PlanningOutcome> PlanAsync(PhaseHarness h, string caseId)
    {
        IReadOnlyList<ArtifactRef> inputs =
        [
            Screens.NewRef(ArtifactTypes.IntakeCaseBrief), Screens.NewRef(ArtifactTypes.PolicyRouting), Screens.NewRef(ArtifactTypes.DiagnosisReport),
            Screens.NewRef(ArtifactTypes.IntakeRedacted),
        ];
        var parameters = new PhaseParameters { Kind = CaseKind.Bug, Channel = TestData.Channel, Routing = TestData.Routing() };
        PhaseInput input = await h.InputAsync(caseId, PhaseKind.Plan, inputs, parameters);
        return await h.RunAsync((PlanningWorkflow wf) => wf.RunAsync(input), input);
    }

    private static RiskPolicyRequest Risk(Scenario scenario) => Assert.Single(scenario.Inputs<RiskPolicyRequest>(nameof(FakeActivities.EvaluateRiskPolicyAsync)));

    [Fact]
    public async Task The_planner_reads_the_screened_guidance_and_the_flags_only()
    {
        await using PhaseHarness h = await PhaseHarness.StartAsync(a => a.Screen(i => Screens.Written(i)));
        PlanningOutcome outcome = await PlanAsync(h, "AD-2026-005101");

        IReadOnlyList<ArtifactRef> planner = h.Scenario.InputsOf(LlmStepIds.SolutionPlanner);
        Assert.DoesNotContain(planner, r => HumanTypes.Contains(r.Type));
        Assert.Single(planner, r => r.Type == ArtifactTypes.IntakeScreened);
        Assert.Single(planner, r => r.Type == ArtifactTypes.IntakeSafetyFlags);
        Assert.Equal(PlanningOutcomeKind.ProposalReady, outcome.Kind);
        Assert.False(Risk(h.Scenario).InjectionFlagged);
    }

    [Fact]
    public async Task A_refused_screen_withholds_the_guidance_and_its_exchange_record_and_raises_the_tier()
    {
        await using PhaseHarness h = await PhaseHarness.StartAsync(a => a.Screen(Screens.Refused));
        PlanningOutcome outcome = await PlanAsync(h, "AD-2026-005102");

        IReadOnlyList<ArtifactRef> planner = h.Scenario.InputsOf(LlmStepIds.SolutionPlanner);
        Assert.DoesNotContain(planner, r => HumanTypes.Contains(r.Type) || r.Type == ArtifactTypes.IntakeScreened);
        Assert.True(Risk(h.Scenario).InjectionFlagged);
        Assert.Equal(PlanningOutcomeKind.ProposalReady, outcome.Kind);
    }

    [Fact]
    public async Task Guidance_whose_flags_raise_risk_raises_the_tier()
    {
        await using PhaseHarness h = await PhaseHarness.StartAsync(a => a.Screen(i => Screens.Written(i)).Flags(injection: true));
        await PlanAsync(h, "AD-2026-005103");

        Assert.True(Risk(h.Scenario).InjectionFlagged);
    }

    [Fact]
    public async Task The_investigating_agent_reads_the_screened_guidance_only()
    {
        await using PhaseHarness h = await PhaseHarness.StartAsync(a => a.Screen(i => Screens.Written(i)));
        IReadOnlyList<ArtifactRef> inputs =
        [
            Screens.NewRef(ArtifactTypes.IntakeCaseBrief), Screens.NewRef(ArtifactTypes.PolicyRouting), Screens.NewRef(ArtifactTypes.IntakeSafetyFlags),
            Screens.NewRef(ArtifactTypes.IntakeRedacted),
        ];
        PhaseInput input = await h.InputAsync("AD-2026-005104", PhaseKind.Investigate, inputs,
            new PhaseParameters { Mode = InvestigationMode.Bug, Kind = CaseKind.Bug, Routing = TestData.Routing() });
        await h.RunAsync((InvestigationWorkflow wf) => wf.RunAsync(input), input);

        Assert.Single(h.Scenario.Steps(), s => s.Step == LlmStepIds.ContentSafetyScreen);
        AgentRunInput investigator = Assert.Single(h.Scenario.Inputs<AgentRunInput>(nameof(FakeActivities.RunInvestigatorAgentAsync)));
        Assert.DoesNotContain(investigator.Inputs, r => r.Type == ArtifactTypes.IntakeRedacted);
        Assert.Single(investigator.Inputs, r => r.Type == ArtifactTypes.IntakeScreened);
    }
}
