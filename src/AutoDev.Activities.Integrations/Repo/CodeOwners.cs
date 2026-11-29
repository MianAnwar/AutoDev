using System.Text;
using System.Text.RegularExpressions;

namespace AutoDev.Activities.Integrations.Repo;

/// <summary>
/// A parsed CODEOWNERS file (GitHub semantics: gitignore-style patterns, last match wins). Used to check that a
/// <c>/autodev revise</c> author is a code owner of the touched paths (spec Sections 6.1 and 8.5).
/// </summary>
public sealed class CodeOwners
{
    private readonly List<(Regex Pattern, IReadOnlyList<string> Owners)> _rules = [];

    /// <summary>Parses CODEOWNERS text; comments and blank lines are skipped.</summary>
    public static CodeOwners Parse(string text)
    {
        var owners = new CodeOwners();
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Split('#', 2)[0].Trim();
            if (line.Length == 0) continue;
            string[] parts = line.Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            owners._rules.Add((ToRegex(parts[0]), parts.Skip(1).Select(o => o.TrimStart('@')).ToList()));
        }
        return owners;
    }

    /// <summary>The owners of <paramref name="path"/>: users as <c>login</c>, teams as <c>org/team</c>.</summary>
    public IReadOnlyList<string> OwnersOf(string path)
    {
        for (int i = _rules.Count - 1; i >= 0; i--)
        {
            if (_rules[i].Pattern.IsMatch(path)) return _rules[i].Owners;
        }
        return [];
    }

    private static Regex ToRegex(string pattern)
    {
        bool anchored = pattern.StartsWith('/') || pattern.TrimEnd('/').Contains('/');
        bool directory = pattern.EndsWith('/');
        string body = pattern.Trim('/');
        var regex = new StringBuilder(anchored ? "^" : "^(?:.*/)?");
        for (int i = 0; i < body.Length; i++)
        {
            char c = body[i];
            if (c == '*' && i + 1 < body.Length && body[i + 1] == '*')
            {
                regex.Append(".*");
                i++;
                if (i + 1 < body.Length && body[i + 1] == '/') i++;
            }
            else if (c == '*') regex.Append("[^/]*");
            else if (c == '?') regex.Append("[^/]");
            else regex.Append(Regex.Escape(c.ToString()));
        }
        // A pattern names a file or everything under a directory of that name.
        regex.Append(directory ? "/.*$" : "(?:/.*)?$");
        return new Regex(regex.ToString(), RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    }
}
