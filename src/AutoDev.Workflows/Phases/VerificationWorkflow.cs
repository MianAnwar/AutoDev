using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Phases;
using Temporalio.Workflows;

namespace AutoDev.Workflows.Phases;

/// <summary>
/// Verification (spec Sections 2.3 rows 26 and 27, 4.2, 8.4 and 12.2 S1-25 to S1-29): <c>ValidateChangeset</c> and
/// <c>EvaluateRiskPolicy</c> over <c>impl.changeset</c> before the build, <c>RunVerification</c> in a fresh sandbox, then
/// <c>change-reviewer</c>. Test failures are results. Paths outside scope, a recomputed tier above the approved one, a
/// diff over the line cap or unlisted assertion changes are a <c>ScopeViolation</c>. Pinned; no external side effects.
/// </summary>
[Workflow(VersioningBehavior = Temporalio.Common.VersioningBehavior.Pinned)]
public sealed class VerificationWorkflow
{
    /// <summary>Runs one verification attempt (<c>case/{caseId}/verify/a{k}</c>).</summary>
    [WorkflowRun]
    public async Task<VerifyOutcome> RunAsync(PhaseInput input)
    {
        var run = new PhaseRun(input);
        VerifyOutcome outcome;
        try
        {
            outcome = await VerifyAsync(run);
        }
        catch (Exception e) when (run.IsDeadline(e))
        {
            outcome = new VerifyOutcome { Kind = VerifyOutcomeKind.Incomplete, PartialRefs = run.Produced };
        }
        await run.WriteManifestAsync(outcome.Kind.ToString());
        return outcome with { SpentUsd = run.SpentUsd };
    }

    private static async Task<VerifyOutcome> VerifyAsync(PhaseRun run)
    {
        RepoPin pin = run.Input.Repo ?? throw new InvalidOperationException("Verification needs a repo pin");
        ArtifactRef changeset = run.In(ArtifactTypes.ImplChangeset) ?? throw new InvalidOperationException("Verification needs a changeset");
        PhaseParameters p = run.Params;

        ChangesetValidationRequest validate = new(run.Scope, changeset, pin, p.ApprovedScope, p.NewFiles, p.PlannedDependencies, ValidationStage.Verification);
        ChangesetValidation validation = await Workflow.ExecuteActivityAsync((IChangesetValidationActivities a) => a.ValidateChangesetAsync(validate),
            run.Within(ActivityOptionsCatalog.ChangesetValidation));
        run.Keep(validation.ReportRef);
        if (!validation.Valid)
        {
            IReadOnlyList<string> outside = [.. validation.Violations.Where(v => v.Code == ChangesetViolationCodes.OutOfScope).Select(v => v.Path)];
            return outside.Count > 0 && outside.Count == validation.Violations.Count
                ? new VerifyOutcome { Kind = VerifyOutcomeKind.ScopeViolation, OutOfScopePaths = outside, DiffLines = validation.DiffLines, ReportRef = validation.ReportRef }
                : new VerifyOutcome { Kind = VerifyOutcomeKind.Fail, FailReasons = ["changeset_rejected"], ReportRef = validation.ReportRef };
        }

        // The approved plan.options lists the public contract changes the changeset may make (Section 8.4).
        RiskPolicyRequest riskRequest = new(run.Scope, RiskSubject.Changeset, changeset, pin, p.Kind ?? CaseKind.Bug, p.ApprovedOptionId,
            p.InjectionFlagged, p.ApprovedTier, p.ApprovedScope, ApprovedOptionRef: run.In(ArtifactTypes.PlanOptions));
        RiskDecision risk = await Workflow.ExecuteActivityAsync((IPolicyActivities a) => a.EvaluateRiskPolicyAsync(riskRequest),
            run.Within(ActivityOptionsCatalog.Integrations));
        run.Keep(risk.Ref);
        if (risk.IsScopeViolation())
        {
            return new VerifyOutcome
            {
                Kind = VerifyOutcomeKind.ScopeViolation, OutOfScopePaths = risk.OutOfScopePaths, RecomputedTier = risk.Tier, DiffLines = risk.DiffLines,
            };
        }

        VerificationRequest verify = new(run.Scope, pin, changeset, run.In(ArtifactTypes.ReproPatch), run.In(ArtifactTypes.PlanOptions));
        VerificationResult result = await Workflow.ExecuteActivityAsync((IVerifyActivities a) => a.RunVerificationAsync(verify),
            run.Within(ActivityOptionsCatalog.VerificationRun));
        run.Keep(result.ReportRef);
        run.Keep([.. result.Attachments]);
        if (result.UnlistedAssertionChanges > 0)
            return new VerifyOutcome { Kind = VerifyOutcomeKind.ScopeViolation, ReportRef = result.ReportRef, DiffLines = validation.DiffLines };
        var reasons = new List<string>();
        if (!result.BuildPassed) reasons.Add("build_failed");
        if (result.BuildPassed && !result.TestsPassed) reasons.Add("tests_failed");
        if (result.BuildInfraChanged) reasons.Add("build_infra_changed");
        if (verify.ReproPatchRef is not null && result.BuildPassed && result.TestsPassed && !result.FailToPass) reasons.Add("fail_to_pass_missing");
        if (reasons.Count > 0) return new VerifyOutcome { Kind = VerifyOutcomeKind.Fail, FailReasons = reasons, ReportRef = result.ReportRef };

        LlmStepResult review = await run.StepAsync(LlmStepIds.ChangeReviewer, [changeset, .. run.Pick(ArtifactTypes.PlanOptions), result.ReportRef]);
        ArtifactRef? findings = PhaseRun.Output(review, ArtifactTypes.ReviewFindings);
        if (findings is not null && (await run.FactsAsync(findings)).Flag(FactKeys.Blocking))
            return new VerifyOutcome { Kind = VerifyOutcomeKind.Fail, FailReasons = ["review_blocking"], ReportRef = result.ReportRef, FindingsRef = findings };
        return new VerifyOutcome { Kind = VerifyOutcomeKind.Pass, ReportRef = result.ReportRef, FindingsRef = findings, DiffLines = validation.DiffLines };
    }
}
