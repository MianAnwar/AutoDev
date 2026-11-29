using AutoDev.Contracts.Artifacts;

namespace AutoDev.Data.Artifacts;

/// <summary>An indexed artifact: its manifest, where it lives and its retention flags.</summary>
/// <param name="StoragePhase">The <c>{NN-phase}</c> folder; with the attempt label, type and sha256 it is the content key.</param>
public sealed record ArtifactIndexEntry(ArtifactManifest Manifest, BlobLocation Location, string StoragePhase, string AttemptLabel, bool Worm, bool LegalHold = false);
