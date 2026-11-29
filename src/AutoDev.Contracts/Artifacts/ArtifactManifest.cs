using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Artifacts;

/// <summary>
/// The per-artifact manifest of spec Section 6.3. Stored as camelCase JSON (<see cref="ArtifactJson.Options"/>) and
/// mirrored to PostgreSQL; it also round-trips through Temporal's default converter.
/// </summary>
public sealed record ArtifactManifest(
    string ArtifactId,
    string Sha256,
    string Type,
    int SchemaVersion,
    string MediaType,
    long Bytes,
    string CaseId,
    string Tenant,
    string Phase,
    int Attempt,
    string? WorkflowId,
    string? RunId,
    ManifestProducer Producer,
    IReadOnlyList<ManifestInput> Inputs,
    ManifestClassification Classification,
    ManifestUsage? Usage,
    ManifestRetention Retention,
    ManifestEncryption? Encryption,
    string? TraceId,
    string? SupersededBy,
    DateTimeOffset CreatedAt)
{
    /// <summary>The reference to this artifact.</summary>
    public ArtifactRef ToRef() => new(ArtifactId, Sha256, Type);
}

/// <summary>Who produced the artifact: an agent, an LLM step, an activity, a workflow or a human decision.</summary>
public sealed record ManifestProducer(
    string Kind,
    string Name,
    string Version,
    string? BuildId = null,
    string? Model = null,
    string? Effort = null,
    string? PromptSha256 = null,
    string? ConfigSnapshot = null);

/// <summary>One input of the lineage graph (Section 6.5).</summary>
public sealed record ManifestInput(string ArtifactId, string Type, string Sha256)
{
    /// <summary>The manifest input for <paramref name="artifact"/>.</summary>
    public static ManifestInput From(ArtifactRef artifact) => new(artifact.Id, artifact.Type, artifact.Sha256);
}

/// <summary><c>classification</c>: data class, PHI flag, redaction state and trust label.</summary>
public sealed record ManifestClassification(string DataClass, bool Phi, string Redaction, TrustLabel Trust);

/// <summary>
/// <c>usage</c>: token counts and USD. <c>CacheWriteTokens</c> is the total cache write; <c>CacheWrite1hTokens</c> is the
/// 1-hour-TTL part, priced at $8.00 per MTok instead of $5.00.
/// </summary>
public sealed record ManifestUsage(long InputTokens, long CacheWriteTokens, long CacheWrite1hTokens, long CacheReadTokens, long OutputTokens, decimal Usd);

/// <summary><c>retention</c>: class, until date and legal hold.</summary>
public sealed record ManifestRetention(RetentionClass Class, DateOnly Until, bool LegalHold);

/// <summary><c>encryption</c>: the customer-managed key that protects the container.</summary>
public sealed record ManifestEncryption(string KeyId);
