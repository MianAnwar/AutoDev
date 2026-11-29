using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Model;

namespace AutoDev.Data.Artifacts;

/// <summary>What to record about an artifact being written (spec Section 6.3 manifest fields).</summary>
/// <param name="Trust">Defaults to the type's trust label (Section 6.1).</param>
/// <param name="Phi">True only for <c>restricted</c> types; the store refuses PHI anywhere else.</param>
public sealed record ArtifactWrite(
    ArtifactScope Scope,
    string Type,
    ManifestProducer Producer,
    DateTimeOffset CreatedAt,
    IReadOnlyList<Contracts.ArtifactRef>? Inputs = null,
    string? WorkflowId = null,
    string? RunId = null,
    ManifestUsage? Usage = null,
    string DataClass = DataClasses.Internal,
    bool Phi = false,
    string Redaction = "n/a",
    TrustLabel? Trust = null,
    int SchemaVersion = 1,
    string? TraceId = null);
