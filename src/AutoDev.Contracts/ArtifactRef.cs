namespace AutoDev.Contracts;

/// <summary>
/// A reference to an immutable, content-addressed artifact: <c>ArtifactRef{id, sha256, type}</c> (spec Section 4.2).
/// Workflow payloads carry these refs, never raw text.
/// </summary>
/// <param name="Id"><c>art_{ULID}</c>.</param>
/// <param name="Sha256">Lowercase hex SHA-256 of the content.</param>
/// <param name="Type">An <see cref="Artifacts.ArtifactTypes"/> name such as <c>plan.options</c>.</param>
public sealed record ArtifactRef(string Id, string Sha256, string Type);
