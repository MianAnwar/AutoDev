using System.Text.Json;
using System.Text.RegularExpressions;

namespace AutoDev.Sandbox.Controller.Verification;

/// <summary>
/// The one protected build-file edit an approved plan may carry (spec Sections 5.3 and 9.1): <c>PackageVersion</c> entries in
/// the root <c>Directory.Packages.props</c> for the new dependencies the approved option lists. Verification keeps that file
/// as the changeset left it, instead of restoring it from the base SHA, only when every changed line in it is an added
/// entry for a listed package. Anything else in the file (a removed or edited line, another element or attribute, an
/// unlisted package, a new, deleted, renamed or binary file, a mode change) leaves it protected, so it is restored and
/// fails verification.
/// </summary>
public static partial class PlannedBuildFiles
{
    /// <summary>The central package versions file at the repository root.</summary>
    public const string PackagesProps = "Directory.Packages.props";

    private const string Header = $"diff --git a/{PackagesProps} b/{PackagesProps}";

    /// <summary>The approved option's <c>newDependencies</c> (NuGet package IDs, case-insensitive); empty without an option.</summary>
    public static IReadOnlySet<string> NewDependencies(byte[]? option)
    {
        var dependencies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (option is null) return dependencies;
        using JsonDocument document = JsonDocument.Parse(option);
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("newDependencies", out JsonElement listed) || listed.ValueKind != JsonValueKind.Array)
            return dependencies;
        foreach (JsonElement id in listed.EnumerateArray())
            if (id.ValueKind == JsonValueKind.String && id.GetString() is { } name && PackageId().IsMatch(name)) dependencies.Add(name);
        return dependencies;
    }

    /// <summary>
    /// <c>[Directory.Packages.props]</c> when the changeset's only change to that root file is planned entries for
    /// <paramref name="newDependencies"/>; otherwise empty.
    /// </summary>
    public static IReadOnlyList<string> Find(string changeset, IReadOnlySet<string> newDependencies)
    {
        if (newDependencies.Count == 0) return [];
        List<string>? section = null;
        foreach (string raw in changeset.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (line.StartsWith("diff --git ", StringComparison.Ordinal))
            {
                if (section is not null) break;
                if (line == Header) section = [];
            }
            else
            {
                section?.Add(line);
            }
        }
        return section is not null && IsPlannedEdit(section, newDependencies) ? [PackagesProps] : [];
    }

    private static bool IsPlannedEdit(List<string> section, IReadOnlySet<string> newDependencies)
    {
        bool inHunk = false;
        int entries = 0;
        foreach (string line in section)
        {
            if (line.StartsWith("@@ ", StringComparison.Ordinal))
            {
                inHunk = true;
                continue;
            }
            if (!inHunk)
            {
                // Only the plain header of a modified text file.
                if (!line.StartsWith("index ", StringComparison.Ordinal) && line != $"--- a/{PackagesProps}" && line != $"+++ b/{PackagesProps}") return false;
                continue;
            }
            if (line.Length == 0 || line[0] is ' ' or '\\') continue;
            if (line[0] != '+') return false;
            string added = line[1..];
            if (added.Trim().Length == 0) continue;
            if (PackageVersion().Match(added) is not { Success: true } entry || !newDependencies.Contains(entry.Groups[1].Value)) return false;
            entries++;
        }
        return entries > 0;
    }

    [GeneratedRegex(@"^\s*<PackageVersion\s+Include=""([A-Za-z0-9_][A-Za-z0-9_.-]{0,99})""\s+Version=""[0-9A-Za-z.+-]{1,64}""\s*/>\s*$")]
    private static partial Regex PackageVersion();

    [GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9_.-]{0,99}$")]
    private static partial Regex PackageId();
}
