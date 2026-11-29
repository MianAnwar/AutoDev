namespace AutoDev.Contracts;

/// <summary>
/// The repo pinned by SHA (spec Section 4.7): owner/name, the catalog base branch and the base SHA. A re-run in
/// Rebase mode uses a new pin.
/// </summary>
/// <param name="PinRef">The <c>repo.pin</c> artifact, when one was written.</param>
public sealed record RepoPin(RepoId Repo, string BaseBranch, string BaseSha, DateTimeOffset PinnedAt, ArtifactRef? PinRef = null);
