using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Phases;
using Temporalio.Exceptions;
using Temporalio.Workflows;

namespace AutoDev.Workflows.Phases;

/// <summary>
/// Learning at a terminal state (spec Sections 2.3 row 34, 4.2 and 12.5 S4-34): <c>retrospective-analyst</c> over the
/// outcome bundle, which excludes quarantined and restricted material. It writes <c>learning.retro</c> and
/// <c>eval.candidate</c> refs for curation by the AI Platform Owner. Started with <c>ParentClosePolicy.Abandon</c>, so the
/// case closes without waiting; best-effort. Pinned.
/// </summary>
[Workflow(VersioningBehavior = Temporalio.Common.VersioningBehavior.Pinned)]
public sealed class LearningWorkflow
{
    /// <summary>Runs the retrospective (<c>case/{caseId}/learn/a1</c>).</summary>
    [WorkflowRun]
    public async Task<LearningOutcome> RunAsync(PhaseInput input)
    {
        var run = new PhaseRun(input);
        try
        {
            IReadOnlyList<ArtifactRef> bundle = [.. input.Inputs.Where(a => a.Type is not ArtifactTypes.IntakeQuarantine and not ArtifactTypes.ChatRawEvent)];
            LlmStepResult retro = await run.StepAsync(LlmStepIds.RetrospectiveAnalyst, bundle);
            await run.WriteManifestAsync(nameof(LearningOutcomeKind.Done));
            return new LearningOutcome
            {
                Kind = LearningOutcomeKind.Done,
                RetroRef = PhaseRun.Output(retro, ArtifactTypes.LearningRetro),
                EvalCandidateRefs = [.. retro.SecondaryOutputs.Where(a => a.Type == ArtifactTypes.EvalCandidate)],
                SpentUsd = run.SpentUsd,
            };
        }
        catch (Exception e) when (run.IsDeadline(e) || (e is ActivityFailureException && !TemporalException.IsCanceledException(e)))
        {
            // Learning never affects the case: a failed or late retrospective ends Incomplete.
            return new LearningOutcome { Kind = LearningOutcomeKind.Incomplete, SpentUsd = run.SpentUsd };
        }
    }
}
