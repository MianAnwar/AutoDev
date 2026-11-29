using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;

// Request records of IArtifactActivities (spec Sections 4.7, 6.1, 6.4 and 6.5).
namespace AutoDev.Contracts.Activities;

/// <summary>Input of <c>WriteManifest</c>: the attempt's <c>manifest.json</c> (<c>case.manifest</c>), written once.</summary>
/// <param name="OutcomeKind">The phase outcome variant, for example <c>Done</c> or <c>Incomplete</c>.</param>
public sealed record AttemptManifestRequest(ArtifactScope Scope, string WorkflowId, string RunId, IReadOnlyList<ArtifactRef> Artifacts, string OutcomeKind);

/// <summary>
/// Input of <c>WriteGateDecision</c>: the WORM <c>gate.decision</c> (refs, hashes and signed tokens; never human text).
/// </summary>
public sealed record GateDecisionRecord(
    ArtifactScope Scope,
    string GateId,
    GateKind Kind,
    int PlanVersion,
    string PlanSha256,
    string Nonce,
    GateStatus Status,
    IReadOnlyList<GateDecision> Decisions);

/// <summary>Input of <c>BuildEscalationPackage</c> (<c>escalation.package</c> for the case owner and Jira).</summary>
/// <param name="ReasonCode">For example <c>implementation_budget_exhausted</c> or <c>not_localized</c>.</param>
public sealed record EscalationPackageRequest(
    ArtifactScope Scope,
    CaseStateName FromState,
    string ReasonCode,
    IReadOnlyList<ArtifactRef> PartialRefs,
    decimal SpentUsd,
    string? RefusalCategory = null);

/// <summary>Input of <c>MarkSuperseded</c>: a re-run marks downstream artifacts <c>supersededBy</c> (Section 4.7).</summary>
/// <param name="SupersededBy">The new attempt's workflow ID or artifact ID.</param>
public sealed record SupersedeRequest(string Tenant, string CaseId, IReadOnlyList<string> ArtifactIds, string SupersededBy, string ReasonCode);

/// <summary>
/// Input of <c>RenderProvenance</c>: the facts of the PR provenance block (Section 6.5: case ID, plan version and digest,
/// approvers, agent versions, model and effort, attempt, verification summary, and the manifest hash of the published
/// changeset). Every value is an ID, digest, version or ref. Producer names, versions, models, efforts and attempts are
/// read from the manifests of <paramref name="ChangesetRef"/> and <paramref name="Producers"/>, never from model text.
/// </summary>
/// <param name="Scope">The publish attempt; gives the case ID and where <c>pr.provenance</c> is written.</param>
/// <param name="ApproverOids">Rendered as UPNs through the principal directory, as in the <c>AutoDev-Approved-By</c> trailer.</param>
/// <param name="ChangesetRef">The <c>impl.changeset</c> being published; its manifest gives the agent and its hash is printed.</param>
/// <param name="VerifyReportRef">The <c>verify.report</c>, summarized as counts.</param>
/// <param name="Producers">Other artifacts whose producer and version are listed, for example <c>pr.narrative</c> and <c>review.findings</c>.</param>
/// <param name="PolicyVersion">The policy release of the approved risk decision.</param>
/// <param name="JiraKey">The case's Jira issue: the only issue reference allowed in the PR body.</param>
public sealed record ProvenanceRequest(
    ArtifactScope Scope,
    int PlanVersion,
    string PlanSha256,
    IReadOnlyList<string> ApproverOids,
    ArtifactRef ChangesetRef,
    ArtifactRef? VerifyReportRef = null,
    IReadOnlyList<ArtifactRef>? Producers = null,
    string? PolicyVersion = null,
    string? JiraKey = null);
