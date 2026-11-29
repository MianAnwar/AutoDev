using AutoDev.Contracts.Catalog;
using Temporalio.Activities;

namespace AutoDev.Contracts.Activities;

/// <summary>
/// The only GitHub write path (spec Sections 2.3 rows 29 to 33, 8.6, 10.4): the Writer App, through
/// <c>autodev-github-proxy</c>. Pushes only to the bot-org fork; opens cross-repo draft PRs; never force-pushes.
/// </summary>
[ActivityInterface(TaskQueues.GitHubWrite, ImplementingGroups.Integrations)]
public interface IGitHubActivities
{
    /// <summary>Reads the PR with ETag; webhooks are only hints.</summary>
    [Activity(ActivityNames.FetchPrState)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.GitHub), "read-only (ETag)")]
    Task<PrState> FetchPrStateAsync(PrRef pr);

    /// <summary>Git Data API commit on the fork branch; asserts head tree = base tree + changeset, else <c>HeadMismatch</c>.</summary>
    [Activity(ActivityNames.CreateBranchAndCommit)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.GitHubPublish), "branch autodev/{caseId}/v{planVersion}; tree SHA compared before commit; recorded parent")]
    Task<CommitResult> CreateBranchAndCommitAsync(CommitRequest request);

    /// <summary>Opens the cross-repo draft PR; looks up by head first; 422 "already exists" counts as success.</summary>
    [Activity(ActivityNames.OpenDraftPullRequest)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.GitHubPublish), "lookup by head {forkOwner}:{branch} before create")]
    Task<PrRef> OpenDraftPullRequestAsync(OpenPrRequest request);

    /// <summary>Refreshes title and body of the case's AutoDev-authored PR (revision rounds, later plan versions).</summary>
    [Activity(ActivityNames.UpdatePullRequest)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.GitHub), "PATCH of title and body is idempotent")]
    Task UpdatePullRequestAsync(PrUpdateRequest request);

    /// <summary>Requests reviewers; 422 falls back to team reviewers, then a PR comment mentioning CODEOWNERS.</summary>
    [Activity(ActivityNames.RequestReviewers)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.GitHub), "requesting an already requested reviewer is a no-op")]
    Task<ReviewerResult> RequestReviewersAsync(ReviewerRequest request);

    /// <summary>Posts a PR comment with a hidden marker.</summary>
    [Activity(ActivityNames.PostPrComment)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.GitHub), "marker <!-- autodev:{caseId}:{eventKey} --> searched first")]
    Task<PrCommentRef> PostPrCommentAsync(PrCommentRequest request);

    /// <summary>Adds labels (for example <c>autodev:stopped</c>).</summary>
    [Activity(ActivityNames.AddPrLabels)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.GitHub), "adding an existing label is a no-op")]
    Task AddPrLabelsAsync(PrLabelRequest request);

    /// <summary>Asks the case owner to re-run a flaky CI run once (no Actions permission).</summary>
    [Activity(ActivityNames.RequestCiRerun)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.GitHub), "marker <!-- autodev:{caseId}:ci-rerun:{runId} --> searched first")]
    Task<PrCommentRef> RequestCiRerunAsync(CiRerunRequest request);
}
