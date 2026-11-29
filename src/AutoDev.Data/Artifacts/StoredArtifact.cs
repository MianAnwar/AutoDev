using AutoDev.Contracts;
using AutoDev.Contracts.Artifacts;

namespace AutoDev.Data.Artifacts;

/// <summary>The result of a write: the ref, the manifest and the location.</summary>
/// <param name="AlreadyExisted">The same content was already stored for this case, phase, attempt and type.</param>
public sealed record StoredArtifact(ArtifactRef Ref, ArtifactManifest Manifest, BlobLocation Location, bool AlreadyExisted);
