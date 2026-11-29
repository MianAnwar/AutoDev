using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Artifacts;

/// <summary>Storage facts for one artifact type (spec Sections 6.1, 6.2 and 6.4).</summary>
/// <param name="RestrictedFolder">For <c>restricted</c> types: <c>raw</c>, <c>transcripts</c>, <c>llm-exchange</c> or <c>error-detail</c>.</param>
/// <param name="Worm">Version-level immutability with a locked policy (approvals and policy decisions).</param>
/// <param name="TenantLevel">Stored in a tenant-level scope (<see cref="ArtifactScope.ForTenant"/>), never in a case.</param>
public sealed record ArtifactTypeInfo(
    string Type,
    ArtifactContainer Container,
    string MediaType,
    string Extension,
    TrustLabel Trust,
    RetentionClass Retention,
    bool Worm = false,
    string? RestrictedFolder = null,
    bool TenantLevel = false);
