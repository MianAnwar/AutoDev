using System.Text.Json.Serialization;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Model;

// Request and response records of IWorkContextActivities: duplicates, overlapping work, revision requests and CI
// summaries (spec Sections 2.3 rows 8, 22a, 30 and 31, 6.1).
namespace AutoDev.Contracts.Activities;

/// <summary>Input of <c>SearchDuplicateCandidates</c>.</summary>
public sealed record DuplicateSearchRequest(ArtifactScope Scope, ArtifactRef BriefRef, RepoId? Repo = null);

/// <summary>One candidate retrieved by code.</summary>
/// <param name="Ref">A case ID or Jira key.</param>
/// <param name="Source"><c>case</c> or <c>jira</c>.</param>
public sealed record DuplicateCandidate(string Ref, string Source, double Score);

/// <summary>
/// Result of <c>SearchDuplicateCandidates</c>: up to 10 candidates. The judge is skipped when none scores at least 0.3;
/// <paramref name="CandidatesRef"/> holds candidate text fenced as untrusted, capped at 2,000 characters each.
/// </summary>
public sealed record DuplicateCandidates(IReadOnlyList<DuplicateCandidate> Candidates, ArtifactRef? CandidatesRef = null)
{
    /// <summary>The judge threshold of Section 2.3 row 8.</summary>
    public const double JudgeThreshold = 0.3;

    /// <summary>True when <c>duplicate-judge</c> should run.</summary>
    public bool WorthJudging() => Candidates.Any(c => c.Score >= JudgeThreshold);
}

/// <summary>Input of <c>FindOverlappingWork</c> (at Planning to AwaitingApproval).</summary>
public sealed record OverlapRequest(ArtifactScope Scope, RepoId Repo, IReadOnlyList<string> PlannedPaths, ArtifactRef BriefRef, string? JiraKey = null);

/// <summary>What overlaps the plan.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<OverlapKind>))]
public enum OverlapKind
{
    OpenCase,
    OpenPr,
    SoftClaim,
    JiraLink,
}

/// <summary>One overlapping item and the shared paths.</summary>
public sealed record OverlapItem(OverlapKind Kind, string Ref, IReadOnlyList<string> Paths);

/// <summary>
/// Result of <c>FindOverlappingWork</c>: a banner the approver must acknowledge. <paramref name="CandidatesRef"/> feeds
/// the <c>duplicate-judge</c> re-run; a likely duplicate goes back to the requester.
/// </summary>
public sealed record OverlapReport(bool HasOverlap, IReadOnlyList<OverlapItem> Items, ArtifactRef? ReportRef = null, ArtifactRef? CandidatesRef = null);

/// <summary>
/// Input of <c>CollectReviewComments</c>: re-reads the <c>/autodev revise</c> comment by ID (eligible author, created
/// after the last AutoDev push, body hash pinned) and ingests that reviewer's unresolved threads.
/// </summary>
public sealed record ReviewCommentsRequest(ArtifactScope Scope, PrRef Pr, long CommentId, string RequestedByLogin, string LastAutoDevPushSha, DateTimeOffset LastAutoDevPushAt);

/// <summary>Result of <c>CollectReviewComments</c>. Each thread passed <c>StoreRawMessage</c> and <c>RedactAndScan</c>.</summary>
/// <param name="RejectionReason">When not accepted: <c>not_eligible</c>, <c>before_last_push</c>, <c>not_found</c>.</param>
/// <param name="ThreadPaths">The repo paths each thread comments on, by index into <paramref name="Threads"/>.</param>
public sealed record ReviewComments(
    bool Accepted,
    string? RejectionReason,
    string? RequestedByOid,
    string? CommentBodySha256,
    IReadOnlyList<RedactionResult> Threads,
    IReadOnlyList<IReadOnlyList<string>>? ThreadPaths = null)
{
    /// <summary>The distinct paths of all threads, ordinal order: <c>RevisionBuildRequest.RequestedPaths</c>.</summary>
    public IReadOnlyList<string> RequestedPaths() =>
        (ThreadPaths ?? []).SelectMany(paths => paths).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
}

/// <summary>
/// Input of <c>BuildRevisionRequest</c>, after <c>content-safety-screen</c> ran on each thread: writes
/// <c>revision.request{round, requestedBy, commentRefs[], quarantineRefs[], scopePaths}</c>.
/// </summary>
public sealed record RevisionBuildRequest(
    ArtifactScope Scope,
    int Round,
    string RequestedByOid,
    string CommentBodySha256,
    IReadOnlyList<ArtifactRef> CommentRefs,
    IReadOnlyList<ArtifactRef> QuarantineRefs,
    IReadOnlyList<string> RequestedPaths,
    IReadOnlyList<string> ApprovedScope);

/// <summary>Result of <c>BuildRevisionRequest</c>; rejected when the requested paths are not a subset of the approved scope.</summary>
public sealed record RevisionRequestResult(bool Accepted, string? RejectionReason, ArtifactRef? RevisionRef, IReadOnlyList<string> ScopePaths);

/// <summary>
/// Input of <c>BuildCiSummary</c>: one CI run of the AutoDev PR (from <c>PrState.LatestCiRunId</c> or a <c>CiEvent</c>).
/// <paramref name="HeadSha"/> pins the run to the head AutoDev pushed; a run for another head is not summarized.
/// </summary>
public sealed record CiSummaryRequest(ArtifactScope Scope, PrRef Pr, long RunId, string HeadSha);

/// <summary>Result of <c>BuildCiSummary</c> (<c>ci.summary</c>, an input of <c>ci-triage</c>). Counts and refs only.</summary>
/// <param name="SummaryRef">Null when the run does not belong to <c>HeadSha</c> or its logs have expired.</param>
public sealed record CiSummaryResult(CiConclusion Conclusion, int FailedJobs, int FailedTests, ArtifactRef? SummaryRef = null);
