namespace AutoDev.Data.Artifacts;

/// <summary>A blob in a tenant's storage: <c>autodev-artifacts-{tenant}</c> / container / name (spec Section 6.2).</summary>
/// <param name="Container"><c>clean</c>, <c>restricted</c>, <c>replays</c> or <c>ledger-anchors</c>.</param>
public sealed record BlobLocation(string Tenant, string Container, string Name)
{
    /// <summary>The logical path, for logs and manifests (no secrets, no content).</summary>
    public string Path() => $"{Contracts.Artifacts.ArtifactPaths.LogicalRoot(Tenant)}/{Container}/{Name}";
}
