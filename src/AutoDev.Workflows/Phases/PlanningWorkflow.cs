using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Phases;
using Temporalio.Workflows;

namespace AutoDev.Workflows.Phases;

/// <summary>
/// Planning (spec Sections 2.3 rows 19 to 22 and 12.2 S1-17 to S1-19): screened human guidance first, then
/// <c>solution-planner</c> and <c>plan-critic</c> in a fresh context (one revision after a blocking critique), the
/// option's scope expanded at the pinned SHA, <c>EvaluateRiskPolicy</c>, <c>RenderProposal</c> (the digest approvals bind
/// to) and outbound DLP on the card. Pinned; no external side effects.
/// </summary>
[Workflow(VersioningBehavior = Temporalio.Common.VersioningBehavior.Pinned)]
public sealed class PlanningWorkflow
{
    /// <summary>Runs one plan version (<c>case/{caseId}/plan/v{n}</c>).</summary>
    [WorkflowRun]
    public async Task<PlanningOutcome> RunAsync(PhaseInput input)
    {
        var run = new PhaseRun(input);
        PlanningOutcome outcome;
        try
        {
            outcome = await PlanAsync(run);
        }
        catch (Exception e) when (run.IsDeadline(e))
        {
            outcome = new PlanningOutcome { Kind = PlanningOutcomeKind.Incomplete, PlanVersion = input.Attempt, PartialRefs = run.Produced };
        }
        await run.WriteManifestAsync(outcome.Kind.ToString());
        return outcome with { SpentUsd = run.SpentUsd };
    }

    private static async Task<PlanningOutcome> PlanAsync(PhaseRun run)
    {
        int version = run.Input.Attempt;
        RepoPin pin = run.Input.Repo ?? throw new InvalidOperationException("Planning needs a repo pin");
        PlanningOutcome refused = new() { Kind = PlanningOutcomeKind.Refused, PlanVersion = version };

        // Human guidance and gate comments arrive redacted (IngestHumanText); screen them before any model reads them. Only
        // the screened text and the flags reach the planner: never the redacted text, nor a refused screen's exchange record.
        IReadOnlyList<ArtifactRef> guidance = [];
        bool injectionFlagged = run.Params.InjectionFlagged;
        IReadOnlyList<ArtifactRef> human = run.All(ArtifactTypes.IntakeRedacted);
        if (human.Count > 0)
        {
            ScreenVerdict screen = await run.ScreenAsync(human);
            guidance = screen.ModelInputs;
            injectionFlagged |= screen.Flagged;
        }
        IReadOnlyList<ArtifactRef> context = [.. run.Pick(ArtifactTypes.IntakeCaseBrief, ArtifactTypes.PolicyRouting, ArtifactTypes.RepoMap,
            ArtifactTypes.InvestigationReport, ArtifactTypes.InvestigationValidation, ArtifactTypes.ImpactAnalysis, ArtifactTypes.ReproResult,
            ArtifactTypes.DiagnosisReport, ArtifactTypes.PlanOptions, ArtifactTypes.PlanCritique), .. guidance];

        LlmStepResult planned = await run.StepAsync(LlmStepIds.SolutionPlanner, context);
        if (planned.Status == LlmStepStatus.Refused || PhaseRun.Output(planned, ArtifactTypes.PlanOptions) is not { } options)
            return refused with { RefusalCategory = planned.RefusalCategory, PartialRefs = run.Produced };
        (ArtifactRef? critique, bool blocking) = await CritiqueAsync(run, options);
        if (blocking)
        {
            // One revision with the critique as feedback; a blocking critique after it escalates.
            LlmStepResult revised = await run.StepAsync(LlmStepIds.SolutionPlanner, [.. context, options, .. new[] { critique }.OfType<ArtifactRef>()]);
            if (revised.Status == LlmStepStatus.Refused || PhaseRun.Output(revised, ArtifactTypes.PlanOptions) is not { } options2)
                return refused with { RefusalCategory = revised.RefusalCategory, PartialRefs = run.Produced };
            options = options2;
            (critique, blocking) = await CritiqueAsync(run, options);
            if (blocking)
                return new PlanningOutcome { Kind = PlanningOutcomeKind.BlockingCritique, PlanVersion = version, OptionsRef = options, CritiqueRef = critique, PartialRefs = run.Produced };
        }

        ArtifactFacts plan = await run.FactsAsync(options, null, pin);
        string? optionId = plan.Get(FactKeys.RecommendedOption);
        CaseKind kind = run.Params.Kind ?? CaseKind.Bug;
        // A flag on the guidance raises the tier like an intake flag (Section 9.1).
        RiskPolicyRequest riskRequest = new(run.Scope, RiskSubject.Plan, options, pin, kind, optionId, injectionFlagged,
            null, plan.ScopePaths, (int)plan.Number(FactKeys.EstimatedLines));
        RiskDecision risk = await Workflow.ExecuteActivityAsync((IPolicyActivities a) => a.EvaluateRiskPolicyAsync(riskRequest),
            run.Within(ActivityOptionsCatalog.Integrations));
        run.Keep(risk.Ref);
        decimal estimate = (decimal)plan.Number(FactKeys.EstimateUsd);

        // The card goes where the gate posts (row 22): the AppSec channel for security-sensitive cases, else the requester's thread.
        ChannelRef cardChannel = run.Params.SecuritySensitive && run.Params.Routing?.AppSecChannel is { } appSec ? appSec
            : run.Params.Channel ?? throw new InvalidOperationException("Planning needs the requester channel");
        RenderProposalRequest render = new(run.Scope, version, options, critique ?? options, risk.Ref, cardChannel.Platform, estimate, run.Params.SecuritySensitive,
            run.In(ArtifactTypes.DiagnosisReport), run.In(ArtifactTypes.ImpactAnalysis), run.In(ArtifactTypes.ReproResult), run.In(ArtifactTypes.IntakeQuarantine));
        ProposalRendering proposal = await Workflow.ExecuteActivityAsync((IChatActivities a) => a.RenderProposalAsync(render),
            run.Within(ActivityOptionsCatalog.ArtifactIo));
        run.Keep(proposal.ProposalRef);

        OutboundScanRequest scan = new(run.Scope, OutboundTarget.ChatPost, proposal.ProposalRef, $"proposal:v{version}");
        DlpResult dlp = await Workflow.ExecuteActivityAsync((IIngestActivities a) => a.ScanOutboundAsync(scan), run.Within(ActivityOptionsCatalog.Redaction));
        run.Keep(dlp.ResultRef);
        if (dlp.Verdict == DlpVerdict.Blocked)
            return new PlanningOutcome { Kind = PlanningOutcomeKind.DlpBlocked, PlanVersion = version, PartialRefs = run.Produced };

        return new PlanningOutcome
        {
            Kind = PlanningOutcomeKind.ProposalReady,
            PlanVersion = version,
            ProposalRef = proposal.ProposalRef,
            PlanSha256 = proposal.PlanSha256,
            Risk = risk,
            EstimateUsd = estimate,
            OptionsRef = options,
            CritiqueRef = critique,
            RecommendedOptionId = optionId,
            ScopePaths = plan.ScopePaths,
            NewFiles = plan.NewFiles,
            PlannedDependencies = plan.Dependencies,
        };
    }

    private static async Task<(ArtifactRef? Critique, bool Blocking)> CritiqueAsync(PhaseRun run, ArtifactRef options)
    {
        LlmStepResult critic = await run.StepAsync(LlmStepIds.PlanCritic, [.. run.Pick(ArtifactTypes.IntakeCaseBrief), options]);
        if (PhaseRun.Output(critic, ArtifactTypes.PlanCritique) is not { } critique) return (null, false);
        ArtifactFacts facts = await run.FactsAsync(critique);
        return (critique, facts.Flag(FactKeys.Blocking));
    }
}
