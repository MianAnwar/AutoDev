using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Tests.Support;

namespace AutoDev.Contracts.Tests.Constants;

/// <summary>The error types, artifact types, scopes and card JSON that phase 3 moved into the contracts.</summary>
public sealed class IntegrationConstantTests
{
    private static readonly string Sha = new('c', 64);

    [Fact]
    public void Group_error_types_are_shared_names_and_fall_back_to_an_infrastructure_park()
    {
        string[] added =
        [
            ErrorTypes.LeaseExpired, ErrorTypes.StaleAttempt, ErrorTypes.PatchConflict, ErrorTypes.UnsupportedPatch, ErrorTypes.RestoreFailed,
            ErrorTypes.EgressNotLocked, ErrorTypes.MaterializeFailed, ErrorTypes.AdminAuth, ErrorTypes.CostReportBadRequest,
        ];
        Assert.Equal(
            ["LeaseExpired", "StaleAttempt", "PatchConflict", "UnsupportedPatch", "RestoreFailed", "EgressNotLocked", "MaterializeFailed", "AdminAuth", "CostReportBadRequest"],
            added);
        Assert.All(added, t => Assert.Contains(t, ErrorTypes.All));
        Assert.Equal(ErrorTypes.All.Count, ErrorTypes.All.Distinct().Count());
        Assert.All(added, t => Assert.Equal(ParkReason.InfrastructureFault, ParkReasons.FromErrorType(t)));
    }

    [Fact]
    public void Phase_3_artifact_types_have_their_container_format_and_trust()
    {
        Assert.Equal((ArtifactContainer.Clean, "json", TrustLabel.UntrustedDerived), Facts(ArtifactTypes.IntakeDuplicateCandidates));
        Assert.Equal((ArtifactContainer.Clean, "json", TrustLabel.UntrustedDerived), Facts(ArtifactTypes.OverlapReport));
        Assert.Equal((ArtifactContainer.Clean, "diff", TrustLabel.UntrustedDerived), Facts(ArtifactTypes.AgentWorkspacePatch));
        Assert.Equal((ArtifactContainer.Clean, "json", TrustLabel.UntrustedDerived), Facts(ArtifactTypes.AgentHandoff));
        Assert.Equal((ArtifactContainer.Clean, "json", TrustLabel.UntrustedDerived), Facts(ArtifactTypes.FinOpsCostReport));
        Assert.Equal(
            ["intake.duplicate_candidates", "overlap.report", "agent.workspace_patch", "agent.handoff", "finops.cost_report"],
            [ArtifactTypes.IntakeDuplicateCandidates, ArtifactTypes.OverlapReport, ArtifactTypes.AgentWorkspacePatch, ArtifactTypes.AgentHandoff, ArtifactTypes.FinOpsCostReport]);
        Assert.Equal([ArtifactTypes.FinOpsCostReport], ArtifactTypes.All.Where(t => t.TenantLevel).Select(t => t.Type));
        Assert.All(ArtifactTypes.All.Where(t => t.TenantLevel), t => Assert.Equal(ArtifactContainer.Clean, t.Container));

        static (ArtifactContainer, string, TrustLabel) Facts(string type)
        {
            ArtifactTypeInfo info = ArtifactTypes.Info(type);
            return (info.Container, info.Extension, info.Trust);
        }
    }

    [Fact]
    public void Screened_intake_text_is_stored_exactly_like_the_redacted_text()
    {
        Assert.Equal("intake.screened", ArtifactTypes.IntakeScreened);
        Assert.True(ArtifactTypes.IsKnown(ArtifactTypes.IntakeScreened));
        ArtifactTypeInfo screened = ArtifactTypes.Info(ArtifactTypes.IntakeScreened);
        Assert.Equal(ArtifactTypes.Info(ArtifactTypes.IntakeRedacted) with { Type = ArtifactTypes.IntakeScreened }, screened);
        Assert.Equal((ArtifactContainer.Clean, "text/plain", "txt", TrustLabel.UntrustedDerived, RetentionClass.CaseArtifact),
            (screened.Container, screened.MediaType, screened.Extension, screened.Trust, screened.Retention));
        Assert.False(screened.Worm || screened.TenantLevel);
        Assert.Null(screened.RestrictedFolder);
        Assert.Equal(ArtifactPaths.CleanBlob("prod", Samples.Scope, ArtifactTypes.IntakeRedacted, Sha).Replace("intake.redacted", "intake.screened"),
            ArtifactPaths.CleanBlob("prod", Samples.Scope, ArtifactTypes.IntakeScreened, Sha));
    }

    [Fact]
    public void Redaction_results_default_to_no_injection_suspected()
    {
        RedactionResult old = Samples.Redaction with { InjectionSuspected = false };
        Assert.False(new RedactionResult(old.RawRef, old.RedactedRef, old.ReportRef, false, false, false, new Dictionary<string, int>()).InjectionSuspected);
        Assert.True(Samples.Redaction.InjectionSuspected);
    }

    [Fact]
    public void Tenant_level_scopes_hold_only_tenant_level_types_under_their_own_folder()
    {
        var day = new DateOnly(2026, 11, 2);
        ArtifactScope scope = ArtifactScope.ForTenant(Samples.Tenant, TenantAreas.FinOps, day);

        Assert.True(scope.IsTenantLevel());
        Assert.False(Samples.Scope.IsTenantLevel());
        Assert.False(Identifiers.IsCaseId(scope.CaseId));
        Assert.Equal($"prod/tenant/finops/2026/11/02/finops.cost_report/{Sha}.json", ArtifactPaths.CleanBlob("prod", scope, ArtifactTypes.FinOpsCostReport, Sha));
        Assert.Throws<ArgumentException>(() => ArtifactPaths.CleanBlob("prod", scope, ArtifactTypes.PlanOptions, Sha));
        Assert.Throws<ArgumentException>(() => ArtifactPaths.CleanBlob("prod", Samples.Scope, ArtifactTypes.FinOpsCostReport, Sha));
        Assert.Throws<ArgumentException>(() => ArtifactPaths.AttemptManifest("prod", scope));
        Assert.Throws<ArgumentException>(() => ArtifactPaths.RestrictedBlob("prod", scope, ArtifactTypes.ErrorDetail, "art_X"));
        Assert.Throws<ArgumentException>(() => ArtifactScope.ForTenant(Samples.Tenant, "billing", day));
        Assert.Throws<ArgumentException>(() => ArtifactPaths.CleanBlob("prod", scope with { Phase = "billing" }, ArtifactTypes.FinOpsCostReport, Sha));
    }

    [Fact]
    public void Gate_card_action_json_is_exactly_the_button_shape()
    {
        var action = new GateCardAction(Samples.CaseId, "case/AD-2026-004211/gate/2", 1, Sha, "nonce-1", DecisionKind.RequestChanges, "A");

        Assert.Equal(
            $"{{\"caseId\":\"AD-2026-004211\",\"gateId\":\"case/AD-2026-004211/gate/2\",\"planVersion\":1,\"planSha256\":\"{Sha}\",\"nonce\":\"nonce-1\",\"decision\":\"RequestChanges\",\"option\":\"A\"}}",
            action.ToJson());
        Assert.DoesNotContain("option", (action with { Option = null }).ToJson());
        Assert.True(GateCardAction.TryParse(action.ToJson(), out GateCardAction? parsed));
        Assert.Equal(action, parsed);
        Assert.False(GateCardAction.TryParse((action with { GateId = "case/AD-2026-000001/gate/2" }).ToJson(), out _));
        Assert.False(GateCardAction.TryParse("{\"caseId\":\"AD-2026-004211\"}", out _));
        Assert.False(GateCardAction.TryParse("not json", out _));
    }

    [Fact]
    public void Review_thread_paths_union_into_the_requested_paths()
    {
        var comments = new ReviewComments(true, null, "oid-chen", Sha, [Samples.Redaction, Samples.Redaction],
            [["src/b.cs", "src/a.cs"], ["src/a.cs", "tests/a.Tests.cs"]]);

        Assert.Equal(["src/a.cs", "src/b.cs", "tests/a.Tests.cs"], comments.RequestedPaths());
        Assert.Empty((comments with { ThreadPaths = null }).RequestedPaths());
    }

    [Fact]
    public void Reacquire_refuses_another_run_or_an_attempt_that_is_not_newer()
    {
        SandboxLease previous = Samples.Sandbox;
        var request = new SandboxReacquireRequest(Samples.Scope, previous.RunId, previous, 2, Samples.Pin, Samples.Ref(ArtifactTypes.AgentWorkspacePatch), true)
        {
            WritableScope = ["src/a.cs", "tests/**"],
        };

        Assert.Null(request.Refusal());
        Assert.Equal(SandboxAttemptApi.StaleAttempt, (request with { NewAttempt = previous.Attempt }).Refusal());
        Assert.Equal(SandboxAttemptApi.RunMismatch, (request with { AgentRunId = "ar_other" }).Refusal());
        SandboxRequest next = request.ToSandboxRequest();
        Assert.Equal((previous.RunId, 2, previous.Mode, request.PatchRef, true), (next.RunId, next.Attempt, next.Mode, next.PatchRef, next.AllowMirrorEgress));
        Assert.Equal(request.WritableScope, next.WritableScope);
        Assert.Equal("/internal/sandboxes/reacquire", SandboxAttemptApi.ReacquirePath);
    }

    [Fact]
    public void Fact_keys_and_facts_read_metadata_only()
    {
        Assert.Equal(FactKeys.All.Count, FactKeys.All.Distinct().Count());
        var facts = new ArtifactFacts(new Dictionary<string, string> { [FactKeys.Blocking] = "TRUE", [FactKeys.Confidence] = "0.93" }, [], [], []);
        Assert.True(facts.Flag(FactKeys.Blocking));
        Assert.Equal(0.93, facts.Number(FactKeys.Confidence));
        Assert.Equal(7, facts.Number(FactKeys.EstimateUsd, 7));
        Assert.Null(ArtifactFacts.Empty.Get(FactKeys.Kind));
    }
}
