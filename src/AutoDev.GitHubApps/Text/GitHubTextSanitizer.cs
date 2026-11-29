using System.Text;
using System.Text.RegularExpressions;

namespace AutoDev.GitHubApps.Text;

/// <summary>
/// Neutralizes model text before it reaches GitHub (spec Sections 6.5 and 9.1, "Unsafe rendering of model text" and
/// "Hidden context exposure"): no HTML (so no spoofed <c>&lt;!-- autodev:... --&gt;</c> markers), no images or links, no
/// clickable URLs, <c>@handles</c> in backticks, closing keywords and cross-references removed. Only the code-built
/// provenance block may reference issues.
/// </summary>
public static partial class GitHubTextSanitizer
{
    /// <summary>Returns <paramref name="modelText"/> safe to embed in a PR body or comment, capped at <paramref name="maxLength"/> characters.</summary>
    public static string Neutralize(string modelText, int maxLength = 20_000)
    {
        string text = StripInvisible(modelText);
        text = text.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal);
        text = Image().Replace(text, "$1");
        text = InlineLink().Replace(text, "$1");
        text = LinkDefinition().Replace(text, "");
        text = Url().Replace(text, m => m.Groups[1].Value + "[:]//" + m.Groups[2].Value);
        text = ClosingKeyword().Replace(text, "refs$2");
        text = CrossReference().Replace(text, "`$1`");
        text = Mention().Replace(text, "`@$1`");
        return text.Length <= maxLength ? text : text[..maxLength] + "\n\n(truncated)";
    }

    /// <summary>A single line (titles): neutralized, newlines collapsed, capped.</summary>
    public static string SingleLine(string modelText, int maxLength = 120)
    {
        string line = Neutralize(modelText.Split('\n', 2)[0].Trim(), maxLength * 2).Replace("\r", "", StringComparison.Ordinal);
        return line.Length <= maxLength ? line : line[..maxLength];
    }

    /// <summary>Removes control characters (except tab and newline) and bidi or zero-width characters.</summary>
    public static string StripInvisible(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            if (c is '\n' or '\t') builder.Append(c);
            else if (char.IsControl(c) || IsInvisible(c)) continue;
            else builder.Append(c);
        }
        return builder.ToString();
    }

    private static bool IsInvisible(char c) =>
        c is >= '​' and <= '‏' or >= '‪' and <= '‮' or >= '⁠' and <= '⁩' or '﻿' or '­' or '᠎';

    [GeneratedRegex(@"!\[([^\]]*)\]\([^)]*\)", RegexOptions.CultureInvariant)]
    private static partial Regex Image();

    [GeneratedRegex(@"\[([^\]]*)\]\([^)]*\)", RegexOptions.CultureInvariant)]
    private static partial Regex InlineLink();

    [GeneratedRegex(@"(?m)^\s*\[[^\]]+\]:\s*\S+.*$", RegexOptions.CultureInvariant)]
    private static partial Regex LinkDefinition();

    [GeneratedRegex(@"\b([A-Za-z][A-Za-z0-9+.-]{1,15}):(?://|\\\\)([^\s]*)", RegexOptions.CultureInvariant)]
    private static partial Regex Url();

    [GeneratedRegex(@"\b(close[sd]?|fix(?:e[sd])?|resolve[sd]?)\b(\s*:?\s+)(?=(?:[\w.-]+/[\w.-]+)?#\d|GH-\d)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ClosingKeyword();

    [GeneratedRegex(@"(?<![\w`&/#])((?:[\w.-]+/[\w.-]+)?#\d+|GH-\d+)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex CrossReference();

    [GeneratedRegex(@"(?<![\w`])@([A-Za-z0-9](?:[A-Za-z0-9-]{0,38})(?:/[A-Za-z0-9._-]*[A-Za-z0-9_-])?)", RegexOptions.CultureInvariant)]
    private static partial Regex Mention();
}
