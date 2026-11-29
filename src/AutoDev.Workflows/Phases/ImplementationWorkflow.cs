using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Phases;
using Temporalio.Workflows;

namespace AutoDev.Workflows.Phases;

/// <summary>
/// Implementation (spec Sections 2.3 rows 23 to 25 and 12.2 S1-23 to S1-24): a fresh writable sandbox at the pinned
/// SHA plus the stored patch, bound to the approved scope plus tests; the Implementer at the attempt's effort with
/// feedback and hand-off notes; and <c>ExtractChangeset</c> (the changeset never comes from model text). Mirror egress is
/// allowed only when the approved plan lists new dependencies. Pinned; no external side effects.
/// </summary>
[Workflow(VersioningBehavior = Temporalio.Common.VersioningBehavior.Pinned)]
public sealed class ImplementationWorkflow
{
    /// <summary>
    /// The test path class of the sample <c>autodev-policy</c> (<c>tool-policy.yaml</c> <c>pathClasses.tests</c>).
    /// TODO(spec §5.3): take the repo's test globs from the routing decision once it carries them; until then sandboxd denies
    /// test writes outside these globs, which fails closed.
    /// </summary>
    public static readonly IReadOnlyList<string> TestGlobs = ["tests/**", "test/**", "**/*.Tests/**", "**/*Tests.cs"];

    private static readonly string[] FeedbackTypes =
        [ArtifactTypes.VerifyReport, ArtifactTypes.ReviewFindings, ArtifactTypes.RevisionRequest, ArtifactTypes.CiTriage, ArtifactTypes.CiSummary];

    private static readonly string[] ContextTypes =
    [
        ArtifactTypes.PlanOptions, ArtifactTypes.DiagnosisReport, ArtifactTypes.ImpactAnalysis, ArtifactTypes.InvestigationReport,
        ArtifactTypes.ReproPatch, ArtifactTypes.RepoMap,
    ];

    /// <summary>
    /// The Implementer sandbox's writable scope (Section 5.3, "the approved scope plus tests"): the approved files, the
    /// declared new files and the test globs. <c>sandboxd</c> binds it, so writes and the extracted changeset stay inside it.
    /// </summary>
    public static IReadOnlyList<string> WritableScope(PhaseParameters p) =>
        [.. p.ApprovedScope.Concat(p.NewFiles).Concat(TestGlobs).Distinct(StringComparer.Ordinal)];

    /// <summary>Runs one implementation attempt (<c>case/{caseId}/implement/a{k}</c>).</summary>
    [WorkflowRun]
    public async Task<ImplOutcome> RunAsync(PhaseInput input)
    {
        var run = new PhaseRun(input);
        ImplOutcome outcome;
        try
        {
            outcome = await ImplementAsync(run);
        }
        catch (Exception e) when (run.IsDeadline(e))
        {
            outcome = new ImplOutcome { Kind = ImplOutcomeKind.Incomplete, PartialRefs = run.Produced };
        }
        await run.WriteManifestAsync(outcome.Kind.ToString());
        return outcome with { SpentUsd = run.SpentUsd };
    }

    private static async Task<ImplOutcome> ImplementAsync(PhaseRun run)
    {
        RepoPin pin = run.Input.Repo ?? throw new InvalidOperationException("Implementation needs a repo pin");
        Effort effort = run.Input.Budget.Effort ?? AgentCatalog.Get(AgentKind.Implementer).EffortForAttempt(1);
        string runId = PhaseRun.NewAgentRunId();
        IReadOnlyList<ArtifactRef> feedback = [.. run.Input.Inputs.Where(a => FeedbackTypes.Contains(a.Type))];
        // The previous attempt's extracted changeset is the stored patch this attempt starts from (row 23). A retried activity
        // attempt resumes from its checkpoint's agent.workspace_patch inside the agent runner (Section 5.4, re-acquire).
        // TODO(spec §5.4): an attempt that ends Incomplete loses its unextracted work; starting the next one from its last
        // agent.workspace_patch needs AgentRunResult to carry that ref (contract request).
        ArtifactRef? storedPatch = run.In(ArtifactTypes.ImplChangeset);
        ArtifactRef? handoff = run.In(ArtifactTypes.AgentHandoff);
        SandboxLease? sandbox = null;
        try
        {
            sandbox = await run.AcquireSandboxAsync(runId, SandboxMode.Writable, pin, storedPatch, run.Params.PlannedDependencies.Count > 0,
                WritableScope(run.Params));
            IReadOnlyList<ArtifactRef> inputs = run.Pick(ContextTypes);
            AgentRunInput agentInput = run.AgentInput(AgentKind.Implementer, runId, effort, inputs, pin, sandbox) with
            {
                Feedback = feedback,
                HandoffNotesRef = handoff,
                ApprovedScope = run.Params.ApprovedScope,
                NewFiles = run.Params.NewFiles,
                PlannedDependencies = run.Params.PlannedDependencies,
                ApprovedTier = run.Params.ApprovedTier,
            };
            AgentRunResult result = await Workflow.ExecuteActivityAsync((IImplementAgentActivities a) => a.RunImplementerAgentAsync(agentInput),
                run.AgentOptions(AgentKind.Implementer));
            run.Spend(result.CostUsd);
            run.Keep(result.ResultRef, result.HandoffNotesRef);
            run.Keep([.. result.TranscriptSegments, result.TranscriptRef]);
            // A retried attempt may have re-acquired its pod (Section 5.4 Resume): extract from and release the lease it ended on.
            SandboxLease current = result.Sandbox ?? sandbox;
            sandbox = current;
            ImplOutcome outcome = new()
            {
                Kind = ImplOutcomeKind.Incomplete,
                Effort = effort,
                ResultRef = result.ResultRef,
                HandoffNotesRef = result.HandoffNotesRef,
                RefusalCategory = result.RefusalCategory,
                BudgetStop = result.BudgetStop,
                RequestedScopePaths = result.RequestedScopePaths,
            };
            switch (result.Status)
            {
                case AgentRunStatus.Completed or AgentRunStatus.BudgetExhausted:
                    // Done, or a partial changeset the next attempt starts from (stored patch).
                    ChangesetExtractionRequest extract = new(run.Scope, current);
                    ChangesetExtraction changeset = await Workflow.ExecuteActivityAsync((ISandboxActivities a) => a.ExtractChangesetAsync(extract),
                        run.Within(ActivityOptionsCatalog.SandboxWork));
                    run.Keep(changeset.ChangesetRef);
                    return outcome with
                    {
                        Kind = result.Status == AgentRunStatus.Completed ? ImplOutcomeKind.Done : ImplOutcomeKind.BudgetExhausted,
                        ChangesetRef = changeset.ChangesetRef,
                        FilesChanged = changeset.FilesChanged,
                        DiffLines = changeset.DiffLines,
                    };
                case AgentRunStatus.ScopeChangeRequested:
                    return outcome with { Kind = ImplOutcomeKind.ScopeChangeRequested, ScopeChangeReasonCode = "request_scope_change" };
                case AgentRunStatus.Blocked:
                    return outcome with { Kind = ImplOutcomeKind.Blocked, PartialRefs = run.Produced };
                case AgentRunStatus.Refused:
                    return outcome with { Kind = ImplOutcomeKind.Refused, PartialRefs = run.Produced };
                case AgentRunStatus.InjectionSuspected:
                    return outcome with { Kind = ImplOutcomeKind.InjectionSuspected, PartialRefs = run.Produced };
                default:
                    return outcome with { PartialRefs = run.Produced };
            }
        }
        finally
        {
            await run.ReleaseSandboxAsync(sandbox);
        }
    }
}
