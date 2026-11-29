using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Phases;
using AutoDev.Contracts.Temporal;
using Temporalio.Exceptions;
using Temporalio.Workflows;

namespace AutoDev.Workflows.Phases;

/// <summary>
/// Publish (spec Sections 2.3 rows 28 and 29, 6.5, 8.6, 10.2 and 12.2 S1-30 to S1-31): <c>pr-narrator</c> and outbound DLP,
/// the provenance block rendered by code (<c>RenderProvenance</c>), <c>ValidateChangeset</c> again on the exact artifact, the lease validity check, then the only GitHub code writes: a
/// commit on <c>autodev/{caseId}/v{planVersion}</c> in the bot-org fork and a cross-repo draft PR (or an update of the
/// case's PR), and explicit reviewer requests. Never force-pushes: a head that is not base plus changeset is a
/// <c>HeadMismatch</c> result. Outbound DLP scans the PR text and the changeset as the commit before anything is pushed,
/// and fails closed. From the commit onward (the point of no return, Section 10.5) a cancellation no longer stops the
/// run: it finishes and returns the PR, so the case records the PR before it applies the cancellation. Pinned.
/// </summary>
[Workflow(VersioningBehavior = Temporalio.Common.VersioningBehavior.Pinned)]
public sealed class PublishWorkflow
{
    /// <summary>Runs one publish attempt (<c>case/{caseId}/publish/a{k}</c>).</summary>
    [WorkflowRun]
    public async Task<PrPublication> RunAsync(PhaseInput input)
    {
        var run = new PhaseRun(input);
        PrPublication outcome;
        try
        {
            outcome = await PublishAsync(run);
        }
        catch (Exception e) when (run.IsDeadline(e))
        {
            outcome = new PrPublication { Kind = PublishOutcomeKind.Incomplete, PartialRefs = run.Produced };
        }
        await run.WriteManifestAsync(outcome.Kind.ToString());
        return outcome with { SpentUsd = run.SpentUsd };
    }

    private static async Task<PrPublication> PublishAsync(PhaseRun run)
    {
        RepoPin pin = run.Input.Repo ?? throw new InvalidOperationException("Publish needs a repo pin");
        PhaseParameters p = run.Params;
        ArtifactRef changeset = run.In(ArtifactTypes.ImplChangeset) ?? throw new InvalidOperationException("Publish needs a changeset");
        RepoLease lease = p.Lease ?? throw new InvalidOperationException("Publish needs a repo lease");
        // Checked before any spend: the case parks for an operator instead of pushing to a guessed organization.
        string forkOwner = ForkOwners.For(p.Routing, pin.Repo, ForkOwners.LocalFallback)
            ?? throw new ApplicationFailureException("The routing policy names no fork owner", errorType: ErrorTypes.PolicyViolation, nonRetryable: true);

        LlmStepResult narrated = await run.StepAsync(LlmStepIds.PrNarrator, [changeset, .. run.Pick(ArtifactTypes.PlanOptions, ArtifactTypes.VerifyReport,
            ArtifactTypes.ReviewFindings, ArtifactTypes.IntakeCaseBrief, ArtifactTypes.DiagnosisReport, ArtifactTypes.ImpactAnalysis)]);
        ArtifactRef narrative = PhaseRun.Output(narrated, ArtifactTypes.PrNarrative) ?? throw new InvalidOperationException("pr-narrator wrote no narrative");

        OutboundScanRequest scan = new(run.Scope, OutboundTarget.PrBody, narrative, $"pr-body:{run.Input.AttemptLabel()}");
        DlpResult dlp = await Workflow.ExecuteActivityAsync((IIngestActivities a) => a.ScanOutboundAsync(scan), run.Within(ActivityOptionsCatalog.Redaction));
        run.Keep(dlp.ResultRef);
        if (dlp.Verdict == DlpVerdict.Blocked) return new PrPublication { Kind = PublishOutcomeKind.DlpBlocked, PartialRefs = run.Produced };

        // The commit is an outbound write too (Section 6.4): its added lines and new files are scanned before the push.
        OutboundScanRequest commitScan = new(run.Scope, OutboundTarget.Commit, changeset, $"commit:{run.Input.AttemptLabel()}");
        DlpResult commitDlp = await Workflow.ExecuteActivityAsync((IIngestActivities a) => a.ScanOutboundAsync(commitScan), run.Within(ActivityOptionsCatalog.Redaction));
        run.Keep(commitDlp.ResultRef);
        if (commitDlp.Verdict == DlpVerdict.Blocked) return new PrPublication { Kind = PublishOutcomeKind.DlpBlocked, PartialRefs = run.Produced };

        // The provenance block is rendered by code from facts and manifests; no model authors it (Section 6.5).
        // TODO(spec §6.5): PhaseParameters carries no Jira key, so the block names no issue yet (contract request).
        IReadOnlyList<ArtifactRef> producers = [narrative, .. run.Pick(ArtifactTypes.ReviewFindings)];
        ProvenanceRequest provenanceRequest = new(run.Scope, p.PlanVersion, p.PlanSha256 ?? "", p.ApproverOids, changeset,
            run.In(ArtifactTypes.VerifyReport), producers, p.Routing?.PolicyVersion);
        ArtifactRef provenance = await Workflow.ExecuteActivityAsync((IArtifactActivities a) => a.RenderProvenanceAsync(provenanceRequest),
            run.Within(ActivityOptionsCatalog.ArtifactIo));
        run.Keep(provenance);

        // The authoritative check again, on the exact artifact being pushed.
        ChangesetValidationRequest validate = new(run.Scope, changeset, pin, p.ApprovedScope, p.NewFiles, p.PlannedDependencies, ValidationStage.Publish);
        ChangesetValidation validation = await Workflow.ExecuteActivityAsync((IChangesetValidationActivities a) => a.ValidateChangesetAsync(validate),
            run.Within(ActivityOptionsCatalog.ChangesetValidation));
        if (!validation.Valid)
            throw new ApplicationFailureException("Changeset rejected at publish", errorType: ErrorTypes.PolicyViolation, nonRetryable: true);

        // The lease token is a validity check before the push, not a fence GitHub enforces (Section 10.2).
        LeaseValidityRequest check = new(lease.CoordinatorId, lease.LeaseId, lease.LeaseToken);
        LeaseValidity validity = await Workflow.ExecuteActivityAsync((IRepoActivities a) => a.CheckRepoLeaseAsync(check), run.Within(ActivityOptionsCatalog.Integrations));
        if (!validity.Valid) return new PrPublication { Kind = PublishOutcomeKind.Incomplete, PartialRefs = run.Produced };

        string branch = IdempotencyKeys.Branch(run.Input.CaseId, p.PlanVersion);
        CommitTrailers trailers = new(run.Input.CaseId, p.PlanVersion, p.PlanSha256 ?? "", p.RequesterOid ?? "", p.ApproverOids,
            $"implementer {AgentCatalog.Model}");
        bool sameBranch = p.ExistingPr?.HeadBranch == branch;
        CommitRequest commit = new(run.Scope, pin, forkOwner, branch, changeset, trailers, pin.BaseSha, lease);
        // The point of no return: a cancellation requested by now stops the publish; after it, nothing is cancelled with the case.
        run.Detach();
        CommitResult committed;
        try
        {
            committed = await Workflow.ExecuteActivityAsync((IGitHubActivities a) => a.CreateBranchAndCommitAsync(commit), run.Within(ActivityOptionsCatalog.GitHubPublish));
        }
        catch (ActivityFailureException e) when (FailureClassifier.RootErrorType(e) == ErrorTypes.HeadMismatch)
        {
            return new PrPublication { Kind = PublishOutcomeKind.HeadMismatch, Branch = branch, PartialRefs = run.Produced };
        }

        PrRef pr;
        PublishOutcomeKind kind;
        if (sameBranch && p.ExistingPr is { } existing)
        {
            PrUpdateRequest update = new(run.Scope, existing, narrative, provenance);
            await Workflow.ExecuteActivityAsync((IGitHubActivities a) => a.UpdatePullRequestAsync(update), run.Within(ActivityOptionsCatalog.GitHub));
            (pr, kind) = (existing, PublishOutcomeKind.Updated);
        }
        else
        {
            IReadOnlyList<string> labels = PrLabels.ForNewPr(p.ApprovedTier ?? RiskTier.Medium, p.Autonomy ?? AutonomyLevel.L2, p.Kind ?? CaseKind.Bug);
            OpenPrRequest open = new(run.Scope, pin.Repo, pin.BaseBranch, forkOwner, branch, narrative, provenance, labels, p.ExistingPr);
            pr = await Workflow.ExecuteActivityAsync((IGitHubActivities a) => a.OpenDraftPullRequestAsync(open), run.Within(ActivityOptionsCatalog.GitHubPublish));
            kind = PublishOutcomeKind.Opened;
            ReviewerRequest reviewers = new(pr, run.Input.CaseId, p.ApproverOids, p.Routing?.Team is { } team ? [team] : []);
            await RequestReviewersAsync(run, reviewers);
        }
        return new PrPublication
        {
            Kind = kind,
            Pr = pr,
            Branch = committed.Branch,
            HeadSha = committed.CommitSha,
            Supersedes = kind == PublishOutcomeKind.Opened ? p.ExistingPr : null,
            NarrativeRef = narrative,
        };
    }

    /// <summary>
    /// Drafts do not auto-request CODEOWNERS. The PR exists by now, so a failure or the soft deadline here is a notification,
    /// never a park or an Incomplete that would lose the PR (Section 10.5).
    /// </summary>
    private static async Task RequestReviewersAsync(PhaseRun run, ReviewerRequest reviewers)
    {
        try
        {
            await Workflow.ExecuteActivityAsync((IGitHubActivities a) => a.RequestReviewersAsync(reviewers), run.Within(ActivityOptionsCatalog.GitHub));
        }
        catch (Exception e) when (e is SoftDeadlineReachedException || (e is ActivityFailureException && !TemporalException.IsCanceledException(e)))
        {
            Workflow.UpsertTypedSearchAttributes(AutoDevSearchAttributes.NotificationDebt.ValueSet(true));
        }
    }
}
