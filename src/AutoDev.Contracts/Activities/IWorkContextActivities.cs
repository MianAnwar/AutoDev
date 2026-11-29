using AutoDev.Contracts.Catalog;
using Temporalio.Activities;

namespace AutoDev.Contracts.Activities;

/// <summary>
/// Other work in flight: duplicate candidates, overlapping work, PR revision requests and CI summaries (spec Sections
/// 2.3 rows 8, 22a, 30 and 31, 6.1). All run on <c>autodev.integrations</c>.
/// </summary>
[ActivityInterface(TaskQueues.Integrations, ImplementingGroups.Integrations)]
public interface IWorkContextActivities
{
    /// <summary>Retrieves up to 10 duplicate candidates (open cases, Jira) for <c>duplicate-judge</c>.</summary>
    [Activity(ActivityNames.SearchDuplicateCandidates)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Integrations), "read-only; candidates artifact content-addressed")]
    Task<DuplicateCandidates> SearchDuplicateCandidatesAsync(DuplicateSearchRequest request);

    /// <summary>Open cases, open PRs and soft path claims on the planned files, or the same Jira link.</summary>
    [Activity(ActivityNames.FindOverlappingWork)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Integrations), "read-only; report content-addressed")]
    Task<OverlapReport> FindOverlappingWorkAsync(OverlapRequest request);

    /// <summary>Re-reads a <c>/autodev revise</c> comment by ID and ingests the reviewer's unresolved threads.</summary>
    [Activity(ActivityNames.CollectReviewComments)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Redaction), "comment re-read by ID; body hash pinned")]
    Task<ReviewComments> CollectReviewCommentsAsync(ReviewCommentsRequest request);

    /// <summary>Writes <c>revision.request</c>; rejects scope paths outside the approved scope.</summary>
    [Activity(ActivityNames.BuildRevisionRequest)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.ArtifactIo), "content-addressed")]
    Task<RevisionRequestResult> BuildRevisionRequestAsync(RevisionBuildRequest request);

    /// <summary>
    /// Builds <c>ci.summary</c> for <c>ci-triage</c> from a CI run of the AutoDev PR, read with the read-only GitHub App:
    /// failed jobs, steps and tests, with redacted and capped log excerpts.
    /// </summary>
    /// <remarks>The default body keeps implementations compiling until G2 implements it; it is never a silent fake.</remarks>
    [Activity(ActivityNames.BuildCiSummary)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Redaction), "read-only; logs re-read by run ID; summary content-addressed")]
    Task<CiSummaryResult> BuildCiSummaryAsync(CiSummaryRequest request) =>
        throw new NotImplementedException("TODO(spec §2.3 row 30): G2 builds ci.summary with the read-only GitHub reader");
}
