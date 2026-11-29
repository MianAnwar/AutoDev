using System.Text.RegularExpressions;

namespace AutoDev.Policy.Changesets;

/// <summary>
/// Checks edits to MSBuild files (spec Sections 5.3 and 9.1): a <c>.csproj</c> may not gain <c>Target</c>,
/// <c>Exec</c>, <c>UsingTask</c> or an unplanned <c>PackageReference</c>, and the only allowed edit to
/// <c>Directory.Packages.props</c> is a <c>PackageVersion</c> entry for a dependency the approved plan lists.
/// </summary>
public static partial class BuildFileInspector
{
    /// <summary>Denied elements found in added project-file text.</summary>
    public static IReadOnlyList<string> DeniedElements(IEnumerable<string> addedLines, IReadOnlyList<string> denied) =>
        addedLines.SelectMany(l => ElementOpen().Matches(l).Select(m => m.Groups[1].Value))
            .Where(e => denied.Contains(e, StringComparer.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Package IDs referenced in added lines (<c>PackageReference</c> or <c>PackageVersion</c>) that the plan does not list.</summary>
    public static IReadOnlyList<string> UnplannedPackages(IEnumerable<string> addedLines, IReadOnlyList<string> planned) =>
        addedLines.SelectMany(l => PackageItem().Matches(l).Select(m => m.Groups[2].Value))
            .Where(id => !planned.Contains(id, StringComparer.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>True when every changed line of the central package file is a planned <c>PackageVersion</c> entry.</summary>
    public static bool IsPlannedPackageVersionEdit(IReadOnlyList<string> added, IReadOnlyList<string> removed, IReadOnlyList<string> planned)
    {
        if (planned.Count == 0 || removed.Any(l => l.Trim().Length > 0) || added.Count == 0) return false;
        return added.Where(l => l.Trim().Length > 0).All(l =>
        {
            Match m = PackageItem().Match(l);
            return m.Success && m.Groups[1].Value == "PackageVersion" && planned.Contains(m.Groups[2].Value, StringComparer.OrdinalIgnoreCase) &&
                   l.Trim().EndsWith("/>", StringComparison.Ordinal);
        });
    }

    [GeneratedRegex(@"<\s*([A-Za-z][\w.]*)\b", RegexOptions.CultureInvariant, 250)]
    private static partial Regex ElementOpen();

    [GeneratedRegex(@"<\s*(PackageReference|PackageVersion)\b[^>]*\b(?:Include|Update)\s*=\s*""([^""]+)""", RegexOptions.CultureInvariant, 250)]
    private static partial Regex PackageItem();
}
