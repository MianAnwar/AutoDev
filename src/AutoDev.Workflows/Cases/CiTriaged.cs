using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Model;

namespace AutoDev.Workflows.Cases;

/// <summary>A failed CI run classified by <c>ci-triage</c> (spec Sections 2.3 row 30 and 4.4 InReview rows).</summary>
/// <param name="SummaryRef">The run's <c>ci.summary</c>, when <c>BuildCiSummary</c> wrote one; a CI repair gets it as feedback.</param>
public sealed record CiTriaged(PrState Pr, long RunId, CiTriageClass Class, ArtifactRef? TriageRef, ArtifactRef? SummaryRef = null);
