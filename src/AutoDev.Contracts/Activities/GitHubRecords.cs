using System.Text.Json.Serialization;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Model;

// Request and response records of IGitHubActivities (spec Sections 2.3 rows 29 to 33, 8.6, 10.4).
// The Writer pushes only to the bot-org fork and opens cross-repo draft PRs; it never force-pushes.
namespace AutoDev.Contracts.Activities;

/// <summary>PR life cycle as read by <c>FetchPrState</c>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PrLifecycle>))]
public enum PrLifecycle
{
    Open,
    Closed,
    Merged,
}

/// <summary>
/// Result of <c>FetchPrState</c> (a read with ETag). The case acts only on this, never on the webhook that woke it.
/// </summary>
/// <param name="NotModified">The ETag matched (304); the values are the cached ones.</param>
public sealed record PrState(
    PrRef Pr,
    PrLifecycle State,
    bool Draft,
    string HeadSha,
    string BaseSha,
    string ETag,
    bool NotModified = false,
    CiConclusion? LatestCi = null,
    long? LatestCiRunId = null,
    DateTimeOffset? LastActivityAt = null);

/// <summary>Commit trailers (Section 8.6). The activity resolves object IDs to UPNs; no <c>Co-authored-by</c> for humans who wrote no code.</summary>
/// <param name="Agent">For example <c>implementer/3.2.0 claude-opus-5-5 effort=high</c>.</param>
public sealed record CommitTrailers(string CaseId, int PlanVersion, string PlanSha256, string RequestedByOid, IReadOnlyList<string> ApprovedByOids, string Agent);

/// <summary>
/// Input of <c>CreateBranchAndCommit</c>: Git Data API commit on the fork (blobs, tree with <c>base_tree</c>, commit
/// without custom author), built against <paramref name="ExpectedParentSha"/>. The head tree must equal the base tree
/// plus the changeset, else <c>HeadMismatch</c>. The lease is re-checked before the push.
/// </summary>
/// <param name="ForkOwner">The bot org, for example <c>ssi-autodev</c>.</param>
/// <param name="Branch"><c>autodev/{caseId}/v{planVersion}</c>.</param>
public sealed record CommitRequest(
    ArtifactScope Scope,
    RepoPin Pin,
    string ForkOwner,
    string Branch,
    ArtifactRef ChangesetRef,
    CommitTrailers Trailers,
    string ExpectedParentSha,
    RepoLease Lease);

/// <summary>Result of <c>CreateBranchAndCommit</c>.</summary>
/// <param name="AlreadyExisted">The tree SHA matched an existing commit (idempotent retry).</param>
public sealed record CommitResult(string Branch, string CommitSha, string TreeSha, bool AlreadyExisted);

/// <summary>PR labels (Section 8.6).</summary>
public static class PrLabels
{
    public const string AiGenerated = "ai-generated";
    public const string Stopped = "autodev:stopped";
    public const string KindFeature = "kind:feature";

    /// <summary><c>risk:&lt;tier&gt;</c>.</summary>
    public static string Risk(RiskTier tier) => $"risk:{tier.ToString().ToLowerInvariant()}";

    /// <summary><c>autonomy:L&lt;n&gt;</c>.</summary>
    public static string Autonomy(AutonomyLevel level) => $"autonomy:{level}";

    /// <summary>The labels for a new draft PR.</summary>
    public static IReadOnlyList<string> ForNewPr(RiskTier tier, AutonomyLevel autonomy, CaseKind kind) =>
        kind == CaseKind.Feature ? [AiGenerated, Risk(tier), Autonomy(autonomy), KindFeature] : [AiGenerated, Risk(tier), Autonomy(autonomy)];
}

/// <summary>
/// Input of <c>OpenDraftPullRequest</c>: a cross-repo draft PR from <c>{HeadOwner}:{HeadBranch}</c>, titled
/// <c>[AutoDev] ...</c>. Looked up by head before create; 422 "already exists" counts as success.
/// </summary>
/// <param name="ProvenanceRef">The deterministic provenance block; the only text allowed to reference issues.</param>
public sealed record OpenPrRequest(
    ArtifactScope Scope,
    RepoId Target,
    string BaseBranch,
    string HeadOwner,
    string HeadBranch,
    ArtifactRef NarrativeRef,
    ArtifactRef ProvenanceRef,
    IReadOnlyList<string> Labels,
    PrRef? Supersedes = null);

/// <summary>Input of <c>UpdatePullRequest</c>: refreshes title and body on the case's AutoDev-authored PR.</summary>
public sealed record PrUpdateRequest(ArtifactScope Scope, PrRef Pr, ArtifactRef NarrativeRef, ArtifactRef ProvenanceRef);

/// <summary>Input of <c>RequestReviewers</c>; drafts do not auto-request CODEOWNERS.</summary>
public sealed record ReviewerRequest(PrRef Pr, string CaseId, IReadOnlyList<string> ReviewerOids, IReadOnlyList<string> TeamSlugs);

/// <summary>How reviewers were finally requested after a 422.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ReviewerFallback>))]
public enum ReviewerFallback
{
    None,
    TeamReviewers,
    CommentMention,
}

/// <summary>Result of <c>RequestReviewers</c>.</summary>
public sealed record ReviewerResult(bool Requested, ReviewerFallback Fallback);

/// <summary>Templated PR comments.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PrCommentKind>))]
public enum PrCommentKind
{
    /// <summary>Cancelled, HandedOff or Abandoned after the PR exists.</summary>
    Stopped,
    /// <summary>A later PR replaced this one.</summary>
    Superseded,
    /// <summary>The reviewer request fell back to mentioning CODEOWNERS.</summary>
    CodeownersMention,
}

/// <summary>Input of <c>PostPrComment</c>; the hidden marker <c>&lt;!-- autodev:{caseId}:{eventKey} --&gt;</c> is searched first.</summary>
public sealed record PrCommentRequest(PrRef Pr, string CaseId, string EventKey, PrCommentKind Kind, IReadOnlyList<ArtifactRef> Refs);

/// <summary>A PR comment.</summary>
public sealed record PrCommentRef(long CommentId, bool AlreadyExisted);

/// <summary>Input of <c>AddPrLabels</c>.</summary>
public sealed record PrLabelRequest(PrRef Pr, string CaseId, IReadOnlyList<string> Labels);

/// <summary>
/// Input of <c>RequestCiRerun</c>: a PR comment asking the case owner to re-run once; AutoDev has no Actions permission.
/// Marker <c>&lt;!-- autodev:{caseId}:ci-rerun:{runId} --&gt;</c>.
/// </summary>
public sealed record CiRerunRequest(PrRef Pr, string CaseId, long RunId, string CaseOwnerOid);
