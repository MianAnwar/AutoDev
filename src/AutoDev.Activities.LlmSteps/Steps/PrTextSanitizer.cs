using System.Text.RegularExpressions;

namespace AutoDev.Activities.LlmSteps.Steps;

/// <summary>
/// Sanitizes <c>pr-narrator</c> text (spec Sections 5.2 and 9.1, unsafe rendering): no HTML, links or images;
/// <c>@handles</c> wrapped in backticks; closing keywords, issue numbers and cross-repo references removed, because
/// only the deterministic provenance block may reference issues.
/// </summary>
public static partial class PrTextSanitizer
{
    /// <summary>The sanitized text.</summary>
    public static string Sanitize(string text)
    {
        string result = HtmlTag().Replace(text, "");
        result = Image().Replace(result, "");
        result = Link().Replace(result, "$1");
        result = BareUrl().Replace(result, "");
        result = ClosingKeyword().Replace(result, "");
        result = CrossRepoReference().Replace(result, "");
        result = IssueReference().Replace(result, "$1");
        result = Handle().Replace(result, m => $"`{m.Value}`");
        return result.Trim();
    }

    [GeneratedRegex(@"<[^>]*>", RegexOptions.CultureInvariant, 250)]
    private static partial Regex HtmlTag();

    [GeneratedRegex(@"!\[[^\]]*\]\([^)]*\)", RegexOptions.CultureInvariant, 250)]
    private static partial Regex Image();

    [GeneratedRegex(@"\[([^\]]*)\]\([^)]*\)", RegexOptions.CultureInvariant, 250)]
    private static partial Regex Link();

    [GeneratedRegex(@"\b(?:https?|ftp)://\S+|\bwww\.\S+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 250)]
    private static partial Regex BareUrl();

    [GeneratedRegex(@"\b(?:close[sd]?|fix(?:e[sd])?|resolve[sd]?)\s*:?\s+(?:[\w.-]+/[\w.-]+)?#\d+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 250)]
    private static partial Regex ClosingKeyword();

    [GeneratedRegex(@"\b[\w.-]+/[\w.-]+#\d+", RegexOptions.CultureInvariant, 250)]
    private static partial Regex CrossRepoReference();

    [GeneratedRegex(@"(^|[\s(])#\d+\b", RegexOptions.CultureInvariant, 250)]
    private static partial Regex IssueReference();

    [GeneratedRegex(@"(?<![`\w])@[A-Za-z0-9][\w-]*(?:/[\w-]+)?", RegexOptions.CultureInvariant, 250)]
    private static partial Regex Handle();
}
