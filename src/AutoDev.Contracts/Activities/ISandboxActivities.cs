using AutoDev.Contracts.Catalog;
using Temporalio.Activities;

namespace AutoDev.Contracts.Activities;

/// <summary>
/// Sandbox life cycle and repo materialization on <c>autodev.sandbox</c> (spec Sections 2.3 rows 12 and 15, 3.1, 5.3).
/// Only <c>repo-fetcher</c> holds the <c>contents: read</c> token; pods receive a git bundle.
/// </summary>
[ActivityInterface(TaskQueues.Sandbox, ImplementingGroups.Sandbox)]
public interface ISandboxActivities
{
    /// <summary>Claims a warm single-use Kata pod, materializes the bundle, restores against the mirror, then locks egress.</summary>
    [Activity(ActivityNames.AcquireSandbox)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.SandboxAcquire), "(runId, attempt) maps to the leased pod")]
    Task<SandboxLease> AcquireSandboxAsync(SandboxRequest request);

    /// <summary>Destroys a sandbox, or every sandbox of the case.</summary>
    [Activity(ActivityNames.ReleaseSandbox)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Sandbox), "releasing a destroyed pod is a no-op")]
    Task ReleaseSandboxAsync(SandboxReleaseRequest request);

    /// <summary>Pins the catalog base branch to a SHA and builds the git bundle (<c>repo.pin</c>).</summary>
    [Activity(ActivityNames.PinRepo)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.RepoFetch), "bundle cache keyed by (repo, sha)")]
    Task<RepoPin> PinRepoAsync(PinRepoRequest request);

    /// <summary>Builds <c>repo.map</c> at the pinned SHA.</summary>
    [Activity(ActivityNames.BuildRepoMap)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.RepoFetch), "cached per SHA")]
    Task<ArtifactRef> BuildRepoMapAsync(RepoMapRequest request);

    /// <summary>Checks that cited line ranges exist at the SHA and quote hashes match.</summary>
    [Activity(ActivityNames.ValidateEvidence)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.SandboxWork), "deterministic for (report, sha)")]
    Task<EvidenceValidation> ValidateEvidenceAsync(EvidenceValidationRequest request);

    /// <summary>Extracts <c>impl.changeset</c> with the hardened pinned git (no external diff drivers or textconv).</summary>
    [Activity(ActivityNames.ExtractChangeset)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.SandboxWork), "content-addressed diff")]
    Task<ChangesetExtraction> ExtractChangesetAsync(ChangesetExtractionRequest request);
}
