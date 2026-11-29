using System.Text;
using System.Text.RegularExpressions;

namespace AutoDev.Sandbox.Daemon.Workspace;

/// <summary>
/// Path globs over workspace-relative paths with <c>/</c> separators: <c>**</c> spans segments, <c>*</c> and <c>?</c> stay
/// inside one segment. A pattern without <c>/</c> matches the file name at any depth (gitignore style), so
/// <c>*.props</c> covers every props file. Used for the bound writable globs, the build-infrastructure paths and (through
/// <see cref="Compile"/>) the PHI-fixture deny-list.
/// </summary>
public static class GlobMatcher
{
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(250);

    /// <summary>True for a relative pattern with no <c>..</c> segment, backslash or control character.</summary>
    public static bool IsValidPattern(string pattern) =>
        pattern.Length is > 0 and <= 512
        && pattern[0] != '/'
        && !pattern.Any(c => c == '\\' || char.IsControl(c))
        && !pattern.Split('/').Contains("..");

    /// <summary>True when <paramref name="relativePath"/> matches any of <paramref name="patterns"/>.</summary>
    public static bool MatchesAny(string relativePath, IEnumerable<string> patterns) => patterns.Any(p => Matches(relativePath, p));

    /// <summary>True when <paramref name="relativePath"/> matches <paramref name="pattern"/>.</summary>
    public static bool Matches(string relativePath, string pattern)
    {
        if (!IsValidPattern(pattern)) return false;
        string effective = pattern.Contains('/') ? pattern : "**/" + pattern;
        return Regex.IsMatch(relativePath, ToRegex(effective), RegexOptions.CultureInvariant, MatchTimeout);
    }

    /// <summary>
    /// Compiles <paramref name="pattern"/> exactly as written, anchored at the root: unlike <see cref="Matches"/>, a pattern
    /// without <c>/</c> gets no <c>**/</c> prefix (<see cref="ReadDenyList"/> normalizes its patterns first).
    /// </summary>
    public static Regex Compile(string pattern, bool ignoreCase) =>
        new(ToRegex(pattern), RegexOptions.CultureInvariant | (ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None), MatchTimeout);

    private static string ToRegex(string pattern)
    {
        var regex = new StringBuilder("^");
        for (int i = 0; i < pattern.Length; i++)
        {
            char c = pattern[i];
            if (c == '*' && i + 1 < pattern.Length && pattern[i + 1] == '*')
            {
                bool slashAfter = i + 2 < pattern.Length && pattern[i + 2] == '/';
                regex.Append(slashAfter ? "(?:.*/)?" : ".*");
                i += slashAfter ? 2 : 1;
            }
            else if (c == '*') regex.Append("[^/]*");
            else if (c == '?') regex.Append("[^/]");
            else regex.Append(Regex.Escape(c.ToString()));
        }
        return regex.Append('$').ToString();
    }
}
