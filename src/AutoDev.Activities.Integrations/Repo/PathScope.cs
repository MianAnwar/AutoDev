using System.Text;
using System.Text.RegularExpressions;

namespace AutoDev.Activities.Integrations.Repo;

/// <summary>
/// Path-set logic for scope checks (spec Sections 4.6, 6.1 and 10.2): an entry is an explicit repo path or a glob
/// (<c>*</c> within a segment, <c>**</c> across segments). Used by drift checks, lease overlap, overlapping work and the
/// revision-request subset rule.
/// </summary>
public static class PathScope
{
    /// <summary>True when <paramref name="path"/> is matched by <paramref name="pattern"/>.</summary>
    public static bool Matches(string pattern, string path) => pattern == path || (IsGlob(pattern) && ToRegex(pattern).IsMatch(path));

    /// <summary>True when any entry of <paramref name="scope"/> covers <paramref name="path"/>.</summary>
    public static bool Covers(IEnumerable<string> scope, string path) => scope.Any(p => Matches(p, path));

    /// <summary>
    /// True when every requested entry lies inside <paramref name="approved"/>: an explicit path must be covered, and a
    /// glob must equal an approved entry or sit under an approved <c>dir/**</c>.
    /// </summary>
    public static bool IsSubset(IEnumerable<string> requested, IReadOnlyList<string> approved) => requested.All(r =>
        IsGlob(r)
            ? approved.Contains(r, StringComparer.Ordinal) || approved.Any(a => a.EndsWith("/**", StringComparison.Ordinal) && r.StartsWith(a[..^2], StringComparison.Ordinal))
            : Covers(approved, r));

    /// <summary>The entries of <paramref name="a"/> that overlap <paramref name="b"/>; two globs overlap when their literal prefixes nest (conservative).</summary>
    public static IReadOnlyList<string> Overlap(IEnumerable<string> a, IReadOnlyList<string> b) => a.Where(x => b.Any(y => Overlaps(x, y))).Distinct().ToList();

    private static bool Overlaps(string x, string y)
    {
        if (!IsGlob(x)) return Matches(y, x);
        if (!IsGlob(y)) return Matches(x, y);
        string px = LiteralPrefix(x), py = LiteralPrefix(y);
        return px.StartsWith(py, StringComparison.Ordinal) || py.StartsWith(px, StringComparison.Ordinal);
    }

    private static bool IsGlob(string value) => value.IndexOfAny(['*', '?', '[']) >= 0;

    private static string LiteralPrefix(string glob) => glob[..glob.IndexOfAny(['*', '?', '['])];

    private static Regex ToRegex(string glob)
    {
        var pattern = new StringBuilder("^");
        for (int i = 0; i < glob.Length; i++)
        {
            char c = glob[i];
            if (c == '*' && i + 1 < glob.Length && glob[i + 1] == '*')
            {
                bool slash = i + 2 < glob.Length && glob[i + 2] == '/';
                pattern.Append(slash ? "(?:.*/)?" : ".*");
                i += slash ? 2 : 1;
            }
            else if (c == '*') pattern.Append("[^/]*");
            else if (c == '?') pattern.Append("[^/]");
            else pattern.Append(Regex.Escape(c.ToString()));
        }
        return new Regex(pattern.Append('$').ToString(), RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    }
}
