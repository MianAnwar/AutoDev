namespace AutoDev.Contracts.Artifacts;

/// <summary>
/// Folders of tenant-level artifact scopes: operations artifacts that belong to no case
/// (<c>{env}/tenant/{area}/{yyyy}/{mm}/{dd}/{type}/{sha256}.{ext}</c> in <c>clean</c>; an AutoDev addition to Section 6.2).
/// </summary>
public static class TenantAreas
{
    /// <summary>FinOps cost reports (Section 10.10).</summary>
    public const string FinOps = "finops";

    /// <summary>All areas.</summary>
    public static IReadOnlyList<string> All { get; } = [FinOps];

    /// <summary>True when <paramref name="area"/> is a known area.</summary>
    public static bool IsValid(string area) => All.Contains(area);
}
