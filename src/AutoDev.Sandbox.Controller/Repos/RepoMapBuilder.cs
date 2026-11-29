using System.Globalization;
using System.Text.Json;
using AutoDev.Contracts;
using AutoDev.Contracts.Artifacts;

namespace AutoDev.Sandbox.Controller.Repos;

/// <summary>One blob of <c>git ls-tree -r -l</c>.</summary>
public sealed record RepoTreeEntry(string Path, long Size);

/// <summary>
/// Builds <c>repo.map</c> (spec Sections 2.3 row 12 and 6.1): file tree, languages, test layout, solutions and projects,
/// and build files, deterministic for a SHA so it can be cached per SHA. The tree is capped at 5,000 paths.
/// </summary>
public static class RepoMapBuilder
{
    /// <summary>At most this many paths in <c>tree</c>.</summary>
    public const int MaxTreePaths = 5000;

    private static readonly Dictionary<string, string> Languages = new(StringComparer.OrdinalIgnoreCase)
    {
        [".cs"] = "C#", [".fs"] = "F#", [".vb"] = "Visual Basic", [".razor"] = "Razor", [".cshtml"] = "Razor",
        [".ts"] = "TypeScript", [".tsx"] = "TypeScript", [".js"] = "JavaScript", [".jsx"] = "JavaScript", [".mjs"] = "JavaScript", [".cjs"] = "JavaScript",
        [".py"] = "Python", [".java"] = "Java", [".go"] = "Go", [".sql"] = "SQL", [".ps1"] = "PowerShell", [".sh"] = "Shell",
        [".css"] = "CSS", [".scss"] = "CSS", [".html"] = "HTML", [".json"] = "JSON", [".yml"] = "YAML", [".yaml"] = "YAML",
        [".xml"] = "XML", [".md"] = "Markdown", [".csproj"] = "MSBuild", [".props"] = "MSBuild", [".targets"] = "MSBuild",
    };

    private static readonly HashSet<string> BuildFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props", "global.json", "NuGet.config",
        "dotnet-tools.json", "package.json", "CODEOWNERS", ".gitattributes", ".gitmodules", "Dockerfile",
    };

    /// <summary>Parses <c>git ls-tree -r -l -z</c> output (blobs only; gitlinks have no size and are skipped).</summary>
    public static IReadOnlyList<RepoTreeEntry> ParseLsTree(string output)
    {
        var entries = new List<RepoTreeEntry>();
        foreach (string record in output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            int tab = record.IndexOf('\t');
            if (tab < 0) continue;
            string[] meta = record[..tab].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (meta.Length < 4 || meta[1] != "blob") continue;
            entries.Add(new RepoTreeEntry(record[(tab + 1)..], long.TryParse(meta[3], CultureInfo.InvariantCulture, out long size) ? size : 0));
        }
        return entries;
    }

    /// <summary>The <c>repo.map</c> JSON body.</summary>
    public static byte[] Build(RepoId repo, string sha, IReadOnlyList<RepoTreeEntry> entries)
    {
        List<RepoTreeEntry> files = entries.OrderBy(e => e.Path, StringComparer.Ordinal).ToList();
        var languages = files
            .Select(f => (Language: Languages.GetValueOrDefault(Path.GetExtension(f.Path)), f.Size))
            .Where(f => f.Language is not null)
            .GroupBy(f => f.Language!)
            .Select(g => new { language = g.Key, files = g.Count(), bytes = g.Sum(f => f.Size) })
            .OrderByDescending(l => l.bytes).ThenBy(l => l.language, StringComparer.Ordinal)
            .ToList();
        var topLevel = files
            .GroupBy(f => f.Path.Contains('/') ? f.Path[..f.Path.IndexOf('/')] : ".")
            .Select(g => new { path = g.Key, files = g.Count() })
            .OrderBy(t => t.path, StringComparer.Ordinal)
            .ToList();
        List<string> projects = files.Select(f => f.Path).Where(p => p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".fsproj", StringComparison.OrdinalIgnoreCase)).ToList();
        List<string> testProjects = projects.Where(IsTestPath).ToList();
        List<string> testFiles = files.Select(f => f.Path).Where(p => IsTestPath(p) && !projects.Contains(p)).ToList();
        List<string> testRoots = testProjects.Concat(testFiles)
            .Select(p => p.Contains('/') ? p[..p.IndexOf('/')] : ".")
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

        var map = new
        {
            schemaVersion = 1,
            repo = repo.FullName(),
            sha,
            files = files.Count,
            bytes = files.Sum(f => f.Size),
            languages,
            topLevel,
            solutions = files.Select(f => f.Path).Where(p => p.EndsWith(".sln", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase)).ToList(),
            projects = projects.Select(p => new { path = p, isTest = testProjects.Contains(p) }).ToList(),
            testLayout = new { testProjects, testRoots, testFiles = testFiles.Count },
            buildFiles = files.Select(f => f.Path).Where(p => BuildFileNames.Contains(Path.GetFileName(p)) || p.StartsWith(".github/workflows/", StringComparison.Ordinal)).ToList(),
            tree = files.Take(MaxTreePaths).Select(f => f.Path).ToList(),
            treeTruncated = files.Count > MaxTreePaths,
        };
        return JsonSerializer.SerializeToUtf8Bytes(map, ArtifactJson.Options);
    }

    // A test project or file: a "test" or "tests" folder, a *Tests/*Test project, or the JavaScript test conventions.
    private static bool IsTestPath(string path)
    {
        string[] segments = path.Split('/');
        string name = segments[^1];
        return segments[..^1].Any(s => s.Equals("test", StringComparison.OrdinalIgnoreCase) || s.Equals("tests", StringComparison.OrdinalIgnoreCase)
                || s.EndsWith(".Tests", StringComparison.OrdinalIgnoreCase) || s.Equals("__tests__", StringComparison.Ordinal))
            || Path.GetFileNameWithoutExtension(name).EndsWith("Tests", StringComparison.Ordinal) && name.EndsWith("proj", StringComparison.OrdinalIgnoreCase)
            || name.Contains(".test.", StringComparison.OrdinalIgnoreCase) || name.Contains(".spec.", StringComparison.OrdinalIgnoreCase);
    }
}
