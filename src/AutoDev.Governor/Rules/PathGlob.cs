using System.Text;
using System.Text.RegularExpressions;

namespace AutoDev.Governor.Rules;

/// <summary>Repository path globs: <c>*</c> matches within one segment, <c>**</c> across segments. Case-sensitive, like Git.</summary>
public static class PathGlob
{
    /// <summary>True when <paramref name="path"/> matches <paramref name="pattern"/>.</summary>
    public static bool IsMatch(string pattern, string path) => ToRegex(pattern).IsMatch(path);

    /// <summary>True when <paramref name="path"/> matches any of <paramref name="patterns"/>.</summary>
    public static bool IsMatchAny(IEnumerable<string> patterns, string path) => patterns.Any(p => IsMatch(p, path));

    private static Regex ToRegex(string pattern)
    {
        var regex = new StringBuilder("^");
        for (int i = 0; i < pattern.Length; i++)
        {
            char c = pattern[i];
            if (c == '*' && i + 1 < pattern.Length && pattern[i + 1] == '*')
            {
                bool slash = i + 2 < pattern.Length && pattern[i + 2] == '/';
                regex.Append(slash ? "(?:.*/)?" : ".*");
                i += slash ? 2 : 1;
            }
            else if (c == '*') regex.Append("[^/]*");
            else if (c == '?') regex.Append("[^/]");
            else regex.Append(Regex.Escape(c.ToString()));
        }
        return new Regex(regex.Append('$').ToString(), RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    }
}
