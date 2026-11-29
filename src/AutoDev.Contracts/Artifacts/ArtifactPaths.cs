using System.Globalization;

namespace AutoDev.Contracts.Artifacts;

/// <summary>
/// The storage layout of spec Section 6.2. Paths are relative to a container; the logical root
/// <c>autodev-artifacts-{tenant}</c> maps to the tenant's storage account, whose containers are <c>clean</c>,
/// <c>restricted</c> and <c>replays</c>. Ledger anchors use the <c>ledger-anchors</c> container. Tenant-level scopes
/// (<see cref="ArtifactScope.ForTenant"/>) use <c>{env}/tenant/{area}/{yyyy}/{mm}/{dd}</c> in <c>clean</c>.
/// </summary>
public static class ArtifactPaths
{
    /// <summary>The ledger anchor container (<c>autodev-ledger-anchors</c> in Section 6.2).</summary>
    public const string LedgerAnchorContainer = "ledger-anchors";

    /// <summary>The logical root <c>autodev-artifacts-{tenant}</c>.</summary>
    public static string LogicalRoot(string tenant) => $"autodev-artifacts-{tenant}";

    /// <summary>
    /// <c>{env}/cases/{yyyy}/{mm}/{caseId}/{NN-phase}/{a|v}{n}/{type}/{sha256}.{ext}</c> in <c>clean</c>, or
    /// <c>{env}/tenant/{area}/{yyyy}/{mm}/{dd}/{type}/{sha256}.{ext}</c> for a tenant-level type and scope.
    /// </summary>
    public static string CleanBlob(string env, ArtifactScope scope, string type, string sha256)
    {
        ArtifactTypeInfo info = ArtifactTypes.Info(type);
        if (info.Container != Model.ArtifactContainer.Clean) throw new ArgumentException($"{type} is not a clean artifact", nameof(type));
        if (info.TenantLevel != scope.IsTenantLevel())
            throw new ArgumentException($"{type} belongs to {(info.TenantLevel ? "a tenant-level" : "a case")} scope", nameof(type));
        string folder = info.TenantLevel ? TenantFolder(env, scope) : AttemptFolder(env, scope);
        return $"{folder}/{type}/{sha256}.{info.Extension}";
    }

    /// <summary><c>{env}/cases/{yyyy}/{mm}/{caseId}/{NN-phase}/{a|v}{n}/manifest.json</c> in <c>clean</c>.</summary>
    public static string AttemptManifest(string env, ArtifactScope scope) => $"{AttemptFolder(env, scope)}/manifest.json";

    /// <summary>
    /// <c>{env}/cases/{yyyy}/{mm}/{caseId}/{raw|transcripts|llm-exchange|error-detail}/{artifactId}.{ext}</c> in <c>restricted</c>.
    /// </summary>
    public static string RestrictedBlob(string env, ArtifactScope scope, string type, string artifactId)
    {
        ArtifactTypeInfo info = ArtifactTypes.Info(type);
        if (info.RestrictedFolder is null) throw new ArgumentException($"{type} is not a restricted artifact", nameof(type));
        // TODO(spec §6.2): the spec stores restricted artifacts as .json.zst; net10.0 has no zstd codec and none is pinned,
        // so they are stored uncompressed under their own extension until a zstd package is approved.
        return $"{CaseFolder(env, scope)}/{info.RestrictedFolder}/{artifactId}.{info.Extension}";
    }

    /// <summary><c>{yyyy}/{mm}/{dd}/{hh}.anchor.json</c> in the ledger anchor container.</summary>
    public static string LedgerAnchor(DateTimeOffset hour)
    {
        DateTimeOffset utc = hour.ToUniversalTime();
        return utc.ToString("yyyy'/'MM'/'dd'/'HH", CultureInfo.InvariantCulture) + ".anchor.json";
    }

    private static string CaseFolder(string env, ArtifactScope scope)
    {
        RequireEnvironment(env);
        DateTimeOffset opened = scope.CaseOpenedAt.ToUniversalTime();
        return $"{env}/cases/{opened:yyyy}/{opened:MM}/{Identifiers.RequireCaseId(scope.CaseId)}";
    }

    private static string TenantFolder(string env, ArtifactScope scope)
    {
        RequireEnvironment(env);
        if (!TenantAreas.IsValid(scope.Phase)) throw new ArgumentException($"Unknown tenant area {scope.Phase}", nameof(scope));
        DateTimeOffset day = scope.CaseOpenedAt.ToUniversalTime();
        return $"{env}/tenant/{scope.Phase}/{day:yyyy}/{day:MM}/{day:dd}";
    }

    private static void RequireEnvironment(string env)
    {
        if (string.IsNullOrWhiteSpace(env) || env.Contains('/')) throw new ArgumentException("Invalid environment name", nameof(env));
    }

    private static string AttemptFolder(string env, ArtifactScope scope)
    {
        if (!Model.StoragePhases.IsValid(scope.Phase)) throw new ArgumentException($"Unknown storage phase {scope.Phase}", nameof(scope));
        if (scope.AttemptLabel.Length < 2 || scope.AttemptLabel.Contains('/')) throw new ArgumentException("Invalid attempt label", nameof(scope));
        return $"{CaseFolder(env, scope)}/{scope.Phase}/{scope.AttemptLabel}";
    }
}
