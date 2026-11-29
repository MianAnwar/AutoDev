using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Phases;
using Microsoft.Extensions.Logging;
using Temporalio.Workflows;

namespace AutoDev.Workflows.Phases;

/// <summary>
/// Investigation (spec Sections 2.3 rows 12 to 18 and 12.2 S1-11 to S1-16): pin the repo, build the repo map, run the
/// Investigator (bug, shadow) or ImpactAnalyst (feature) in a read-only sandbox, validate its evidence, then for bugs
/// the Reproducer in a tests-only sandbox, <c>ConfirmRepro</c> and <c>diagnosis-synthesizer</c>. Feature mode skips the
/// Reproducer, <c>ConfirmRepro</c> and diagnosis. Pinned; no external side effects.
/// </summary>
[Workflow(VersioningBehavior = Temporalio.Common.VersioningBehavior.Pinned)]
public sealed class InvestigationWorkflow
{
    /// <summary>Runs one investigation attempt (<c>case/{caseId}/investigate/a{n}</c>).</summary>
    [WorkflowRun]
    public async Task<InvestigationOutcome> RunAsync(PhaseInput input)
    {
        var run = new PhaseRun(input);
        InvestigationMode mode = run.Params.Mode ?? InvestigationMode.Bug;
        InvestigationOutcome outcome;
        try
        {
            outcome = await InvestigateAsync(run, mode);
        }
        catch (Exception e) when (run.IsDeadline(e))
        {
            outcome = new InvestigationOutcome { Kind = InvestigationOutcomeKind.Incomplete, Mode = mode, PartialRefs = run.Produced };
        }
        await run.WriteManifestAsync(outcome.Kind.ToString());
        return outcome with { SpentUsd = run.SpentUsd };
    }

    private static async Task<InvestigationOutcome> InvestigateAsync(PhaseRun run, InvestigationMode mode)
    {
        RepoPin pin = run.Input.Repo ?? await PinAsync(run);
        RepoMapRequest mapRequest = new(run.Scope, pin);
        ArtifactRef repoMap = await Workflow.ExecuteActivityAsync((ISandboxActivities a) => a.BuildRepoMapAsync(mapRequest),
            run.Within(ActivityOptionsCatalog.RepoFetch));
        run.Keep(pin.PinRef, repoMap);
        InvestigationOutcome result = new() { Kind = InvestigationOutcomeKind.Incomplete, Mode = mode, Repo = pin, RepoMapRef = repoMap };

        AgentKind explorer = mode == InvestigationMode.Feature ? AgentKind.ImpactAnalyst : AgentKind.Investigator;
        // Operator guidance and escalation comments arrive redacted (IngestHumanText); only their screened text reaches an agent.
        IReadOnlyList<ArtifactRef> guidance = [];
        IReadOnlyList<ArtifactRef> human = run.All(ArtifactTypes.IntakeRedacted);
        if (human.Count > 0) guidance = (await run.ScreenAsync(human)).ModelInputs;
        IReadOnlyList<ArtifactRef> context = [.. run.Pick(ArtifactTypes.IntakeCaseBrief, ArtifactTypes.PolicyRouting, ArtifactTypes.IntakeSafetyFlags), repoMap,
            .. guidance];
        AgentRunResult explored = await RunExplorerAsync(run, explorer, context, pin, SandboxMode.ReadOnly);
        if (Stop(explored.Status) is { } stop) return result with { Kind = stop, RefusalCategory = explored.RefusalCategory, PartialRefs = run.Produced };
        if (explored.OutputRef is not { } report) return result with { Kind = InvestigationOutcomeKind.NotLocalized, PartialRefs = run.Produced };

        EvidenceValidationRequest evidence = new(run.Scope, pin, report);
        EvidenceValidation validation = await Workflow.ExecuteActivityAsync((ISandboxActivities a) => a.ValidateEvidenceAsync(evidence),
            run.Within(ActivityOptionsCatalog.SandboxWork));
        run.Keep(validation.ValidationRef);
        result = result with { ReportRef = report, ValidationRef = validation.ValidationRef };
        // None of the cited evidence holds at the pinned SHA: not localized (the case re-runs once, then escalates).
        if (validation.ValidCount == 0) return result with { Kind = InvestigationOutcomeKind.NotLocalized, PartialRefs = run.Produced };
        if (mode == InvestigationMode.Feature)
        {
            Workflow.Logger.LogInformation("Feature mode: Reproducer, ConfirmRepro and diagnosis skipped");
            return result with { Kind = InvestigationOutcomeKind.ImpactAnalyzed };
        }

        result = await ReproduceAsync(run, result, pin, [.. context, report, validation.ValidationRef]);
        IReadOnlyList<ArtifactRef> diagnosisInputs = [.. run.Pick(ArtifactTypes.IntakeCaseBrief), report, validation.ValidationRef,
            .. new[] { result.ReproResultRef }.OfType<ArtifactRef>()];
        LlmStepResult diagnosis = await run.StepAsync(LlmStepIds.DiagnosisSynthesizer, diagnosisInputs);
        if (diagnosis.Status == LlmStepStatus.Refused)
            return result with { Kind = InvestigationOutcomeKind.Refused, RefusalCategory = diagnosis.RefusalCategory, PartialRefs = run.Produced };
        return result with { Kind = InvestigationOutcomeKind.Diagnosed, DiagnosisRef = PhaseRun.Output(diagnosis, ArtifactTypes.DiagnosisReport) };
    }

    private static async Task<RepoPin> PinAsync(PhaseRun run)
    {
        // The base branch comes only from the service catalog (routing), never from the report.
        RoutingDecision routing = run.Params.Routing ?? throw new InvalidOperationException("Investigation needs a routing decision");
        PinRepoRequest request = new(run.Scope, routing.Repo ?? throw new InvalidOperationException("Routing has no repo"), routing.BaseBranch ?? "main");
        return await Workflow.ExecuteActivityAsync((ISandboxActivities a) => a.PinRepoAsync(request), run.Within(ActivityOptionsCatalog.RepoFetch));
    }

    private static async Task<InvestigationOutcome> ReproduceAsync(PhaseRun run, InvestigationOutcome result, RepoPin pin, IReadOnlyList<ArtifactRef> context)
    {
        AgentRunResult repro = await RunExplorerAsync(run, AgentKind.Reproducer, context, pin, SandboxMode.TestsOverlay);
        if (repro.Status is not AgentRunStatus.Completed || repro.OutputRef is not { } patch)
            return result with { Repro = repro.Status == AgentRunStatus.NotReproduced ? ReproStatus.NotReproduced : ReproStatus.NotAttempted };
        // The tests submit_repro named are values from the Reproducer; ConfirmRepro validates them before filtering on them.
        ReproConfirmRequest confirm = new(run.Scope, pin, patch) { ReproTestNames = repro.ReproTestNames };
        ReproConfirmation confirmation = await Workflow.ExecuteActivityAsync((IVerifyActivities a) => a.ConfirmReproAsync(confirm),
            run.Within(ActivityOptionsCatalog.VerificationRun));
        run.Keep(confirmation.ResultRef);
        return result with { ReproPatchRef = patch, ReproResultRef = confirmation.ResultRef, Repro = confirmation.Status };
    }

    private static async Task<AgentRunResult> RunExplorerAsync(PhaseRun run, AgentKind agent, IReadOnlyList<ArtifactRef> inputs, RepoPin pin, SandboxMode mode)
    {
        string runId = PhaseRun.NewAgentRunId();
        SandboxLease? sandbox = null;
        try
        {
            sandbox = await run.AcquireSandboxAsync(runId, mode, pin);
            AgentRunInput input = run.AgentInput(agent, runId, AgentCatalog.Get(agent).EffortForAttempt(1), inputs, pin, sandbox);
            ActivityOptions options = run.AgentOptions(agent);
            AgentRunResult result = agent switch
            {
                AgentKind.ImpactAnalyst => await Workflow.ExecuteActivityAsync((IExploreAgentActivities a) => a.RunImpactAnalystAgentAsync(input), options),
                AgentKind.Reproducer => await Workflow.ExecuteActivityAsync((IExploreAgentActivities a) => a.RunReproducerAgentAsync(input), options),
                _ => await Workflow.ExecuteActivityAsync((IExploreAgentActivities a) => a.RunInvestigatorAgentAsync(input), options),
            };
            run.Spend(result.CostUsd);
            run.Keep(result.OutputRef);
            run.Keep([.. result.TranscriptSegments, result.TranscriptRef]);
            sandbox = result.Sandbox ?? sandbox;                           // a retried attempt may have re-acquired its pod (Section 5.4)
            return result;
        }
        finally
        {
            await run.ReleaseSandboxAsync(sandbox);
        }
    }

    private static InvestigationOutcomeKind? Stop(AgentRunStatus status) => status switch
    {
        AgentRunStatus.NotLocalized => InvestigationOutcomeKind.NotLocalized,
        AgentRunStatus.BudgetExhausted => InvestigationOutcomeKind.BudgetExhausted,
        AgentRunStatus.Refused => InvestigationOutcomeKind.Refused,
        AgentRunStatus.InjectionSuspected => InvestigationOutcomeKind.InjectionSuspected,
        AgentRunStatus.Incomplete or AgentRunStatus.Blocked => InvestigationOutcomeKind.Incomplete,
        _ => null,
    };
}
