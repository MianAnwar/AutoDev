using AutoDev.Contracts;

namespace AutoDev.Sandbox.Controller.Repos;

/// <summary>A git bundle at a pinned SHA in the content-addressed cache (spec Section 3.1).</summary>
/// <param name="Sha256">Lowercase hex SHA-256 of the bundle file; <c>sandboxd</c> re-checks it in <c>Materialize</c>.</param>
public sealed record RepoBundle(RepoId Repo, string Sha, string Path, string Sha256, long Length)
{
    /// <summary>The inbox file name inside the pod (<c>Materialize.bundle_ref</c>).</summary>
    public string BundleRef => $"{Sha}.bundle";
}
