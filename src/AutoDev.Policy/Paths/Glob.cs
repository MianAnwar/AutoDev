using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;

namespace AutoDev.Policy.Paths;

/// <summary>
/// Repo-relative path globs as policy files write them (spec Sections 5.3, 8.4 and 9.1): <c>**</c> spans segments,
/// <c>*</c> and <c>?</c> stay inside one segment, a leading <c>/</c> anchors at the repo root, and a pattern without a
/// slash matches the file name at any depth (CODEOWNERS and gitignore style). Compiled patterns are cached.
/// </summary>
public static class Glob
{
    private static readonly ConcurrentDictionary<(string Pattern, bool IgnoreCase), Regex> Cache = new();

    /// <summary>True when <paramref name="path"/> matches <paramref name="pattern"/>.</summary>
    public static bool IsMatch(string pattern, string path, bool ignoreCase = false) =>
        Cache.GetOrAdd((pattern, ignoreCase), static key => Compile(key.Pattern, key.IgnoreCase)).IsMatch(path);

    /// <summary>True when <paramref name="path"/> matches any of <paramref name="patterns"/>.</summary>
    public static bool MatchesAny(IEnumerable<string> patterns, string path, bool ignoreCase = false) =>
        patterns.Any(p => IsMatch(p, path, ignoreCase));

    /// <summary>True when the pattern contains a wildcard.</summary>
    public static bool HasWildcard(string pattern) => pattern.IndexOfAny(['*', '?', '[']) >= 0;

    /// <summary>The literal part of a pattern before its first wildcard, for example <c>src/Payroll/</c> for <c>src/Payroll/**</c>.</summary>
    public static string LiteralPrefix(string pattern)
    {
        int wildcard = pattern.IndexOfAny(['*', '?', '[']);
        return (wildcard < 0 ? pattern : pattern[..wildcard]).TrimStart('/');
    }

    /// <summary>
    /// Concrete repo-relative paths spelled from <paramref name="pattern"/> itself: <c>*</c> and <c>?</c> become a
    /// placeholder, <c>**</c> is both dropped and kept as one segment, a class gives its first member and each
    /// <c>{a,b}</c> alternative is tried. <c>tests/fixtures/phi/**</c> gives <c>tests/fixtures/phi</c> and
    /// <c>tests/fixtures/phi/x</c>; <c>**/*.phi.json</c> gives <c>x.phi.json</c> and <c>x/x.phi.json</c>.
    /// </summary>
    public static IReadOnlyList<string> Witnesses(string pattern)
    {
        const int MaxWitnesses = 64;
        string body = pattern.Trim().TrimStart('/');
        var witnesses = new List<string> { "" };
        for (int i = 0; i < body.Length && witnesses.Count <= MaxWitnesses; i++)
        {
            char c = body[i];
            string[] options;
            if (c == '*' && i + 1 < body.Length && body[i + 1] == '*') { options = ["", "x"]; i++; }
            else if (c is '*' or '?') options = ["x"];
            else if (c == '[' && body.IndexOf(']', i + 1) is var close and > 0)
            {
                string members = body[(i + 1)..close].TrimStart('!', '^');
                options = [members.Length > 0 ? members[..1] : "x"];
                i = close;
            }
            else if (c == '{' && body.IndexOf('}', i + 1) is var end and > 0)
            {
                options = body[(i + 1)..end].Split(',');
                i = end;
            }
            else options = [c.ToString()];
            witnesses = witnesses.SelectMany(w => options.Select(o => w + o)).ToList();
        }
        return witnesses.Select(RepoPaths.Normalize).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
    }

    private static Regex Compile(string pattern, bool ignoreCase)
    {
        string body = pattern.Trim();
        bool anchored = body.StartsWith('/') || body.TrimEnd('/').Contains('/');
        body = body.TrimStart('/');
        if (body.EndsWith('/')) body += "**";

        var regex = new StringBuilder(anchored ? "^" : "^(?:.*/)?");
        for (int i = 0; i < body.Length; i++)
        {
            char c = body[i];
            if (c == '*' && i + 1 < body.Length && body[i + 1] == '*')
            {
                bool segmentStart = i == 0 || body[i - 1] == '/';
                bool slashAfter = i + 2 < body.Length && body[i + 2] == '/';
                if (segmentStart && slashAfter) { regex.Append("(?:.*/)?"); i += 2; }
                else { regex.Append(".*"); i += 1; }
            }
            else if (c == '*') regex.Append("[^/]*");
            else if (c == '?') regex.Append("[^/]");
            else regex.Append(Regex.Escape(c.ToString()));
        }
        regex.Append('$');
        RegexOptions options = RegexOptions.CultureInvariant | (ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None);
        return new Regex(regex.ToString(), options, TimeSpan.FromMilliseconds(250));
    }
}
