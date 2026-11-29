using AutoDev.Policy.Paths;

namespace AutoDev.Policy.Directory;

/// <summary>A parsed CODEOWNERS file: the last matching rule wins, as GitHub evaluates it (spec Section 8.4).</summary>
public sealed class CodeOwnersFile
{
    private readonly List<(string Pattern, IReadOnlyList<string> Owners)> _rules;

    private CodeOwnersFile(List<(string Pattern, IReadOnlyList<string> Owners)> rules) => _rules = rules;

    /// <summary>An empty file: nobody owns anything.</summary>
    public static CodeOwnersFile Empty { get; } = new([]);

    /// <summary>Parses CODEOWNERS text (comments and blank lines ignored).</summary>
    public static CodeOwnersFile Parse(string text)
    {
        var rules = new List<(string, IReadOnlyList<string>)>();
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            int hash = line.IndexOf('#', StringComparison.Ordinal);
            if (hash >= 0) line = line[..hash].Trim();
            if (line.Length == 0) continue;
            string[] parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            string pattern = parts[0] == "*" ? "**" : parts[0];
            rules.Add((pattern, parts.Skip(1).ToList()));
        }
        return new CodeOwnersFile(rules);
    }

    /// <summary>The owner handles of <paramref name="path"/> (empty when no rule matches).</summary>
    public IReadOnlyList<string> OwnersOf(string path)
    {
        for (int i = _rules.Count - 1; i >= 0; i--)
            if (Glob.IsMatch(_rules[i].Pattern, path)) return _rules[i].Owners;
        return [];
    }
}
