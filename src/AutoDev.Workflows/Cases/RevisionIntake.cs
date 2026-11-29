using AutoDev.Contracts;
using AutoDev.Contracts.Activities;

namespace AutoDev.Workflows.Cases;

/// <summary>
/// The result of reading a <c>/autodev revise</c> comment (spec Section 4.4): <c>CollectReviewComments</c>, the content
/// screen of each thread and <c>BuildRevisionRequest</c>.
/// </summary>
/// <param name="Accepted">False when the comment was not eligible or the paths left the approved scope.</param>
public sealed record RevisionIntake(bool Accepted, string? RejectionReason, ArtifactRef? RevisionRef, IReadOnlyList<string> ScopePaths, PrState? Pr)
{
    /// <summary>
    /// Reading the PR or the comment failed after its retries: the case stays InReview and reads it again with the next
    /// reconcile instead of parking (Section 10.6, review finding WF-7).
    /// </summary>
    public bool ReadFailed { get; init; }

    /// <summary>The read failed; the comment is kept for the next reconcile.</summary>
    public static RevisionIntake RetryLater { get; } = new(false, "read_failed", null, [], null) { ReadFailed = true };
}
