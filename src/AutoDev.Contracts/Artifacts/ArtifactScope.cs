using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Artifacts;

/// <summary>
/// Where an activity's artifacts belong: the case, its open month and the <c>{NN-phase}/{a|v}{n}</c> folder of
/// spec Section 6.2. Every artifact-producing activity input carries one. A tenant-level scope
/// (<see cref="ForTenant"/>) holds operations artifacts that belong to no case, such as FinOps cost reports.
/// </summary>
/// <param name="CaseId">The case ID, or <see cref="TenantLevelCaseId"/> for a tenant-level scope.</param>
/// <param name="CaseOpenedAt">When the case was received; gives the <c>{yyyy}/{mm}</c> path segment. For a tenant-level
/// scope, the UTC day the artifacts belong to.</param>
/// <param name="Phase">A <see cref="StoragePhases"/> folder such as <c>40-implement</c>, or a <see cref="TenantAreas"/> value.</param>
/// <param name="AttemptLabel"><c>a{n}</c>, <c>v{n}</c> or <c>a{k}.r{m}</c>; <c>a1</c> for a tenant-level scope.</param>
public sealed record ArtifactScope(string Tenant, string CaseId, DateTimeOffset CaseOpenedAt, string Phase, string AttemptLabel)
{
    /// <summary>The <see cref="CaseId"/> of tenant-level scopes. It is not a valid case ID, so it never collides with one.</summary>
    public const string TenantLevelCaseId = "tenant";

    /// <summary>
    /// The tenant-level scope of <paramref name="area"/> for one UTC <paramref name="day"/>
    /// (<c>{env}/tenant/{area}/{yyyy}/{mm}/{dd}</c>). Only <see cref="ArtifactTypeInfo.TenantLevel"/> types are stored here.
    /// </summary>
    public static ArtifactScope ForTenant(string tenant, string area, DateOnly day)
    {
        if (!TenantAreas.IsValid(area)) throw new ArgumentException($"Unknown tenant area {area}", nameof(area));
        return new(tenant, TenantLevelCaseId, new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero), area, "a1");
    }

    /// <summary>True for a tenant-level scope (no case).</summary>
    public bool IsTenantLevel() => CaseId == TenantLevelCaseId;

    /// <summary>The scope of a phase attempt.</summary>
    public static ArtifactScope ForPhase(string tenant, string caseId, DateTimeOffset caseOpenedAt, PhaseKind phase, string attemptLabel) =>
        new(tenant, Identifiers.RequireCaseId(caseId), caseOpenedAt, phase.StorageFolder(), attemptLabel);

    /// <summary>The scope of gate <c>n</c> (<c>30-gate/a{n}</c>).</summary>
    public static ArtifactScope ForGate(string tenant, string caseId, DateTimeOffset caseOpenedAt, int gateNumber) =>
        new(tenant, Identifiers.RequireCaseId(caseId), caseOpenedAt, StoragePhases.Gate, $"a{gateNumber}");

    /// <summary>The scope of PR review round <c>n</c> (<c>60-review/a{n}</c>).</summary>
    public static ArtifactScope ForReview(string tenant, string caseId, DateTimeOffset caseOpenedAt, int round) =>
        new(tenant, Identifiers.RequireCaseId(caseId), caseOpenedAt, StoragePhases.Review, $"a{round}");
}
