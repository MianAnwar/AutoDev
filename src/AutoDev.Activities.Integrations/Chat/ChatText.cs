using System.Text;
using System.Text.RegularExpressions;
using AutoDev.GitHubApps.Text;

namespace AutoDev.Activities.Integrations.Chat;

/// <summary>
/// Escapes and neutralizes text for chat (spec Section 9.1, "Unsafe rendering of model text"). Slack: no <c>&lt;!...&gt;</c>,
/// <c>&lt;@...&gt;</c>, <c>&lt;#...&gt;</c> or <c>&lt;http...&gt;</c> markup, no broadcast mentions, <c>&amp;&lt;&gt;</c>
/// escaped in mrkdwn. Teams: escaped TextBlocks with no markdown links or <c>&lt;at&gt;</c> mentions. Both: no clickable
/// URLs (defanged), no bidi or invisible characters. Links come only from <see cref="CardLink"/>.
/// </summary>
public static partial class ChatText
{
    /// <summary>The longest text a card line may hold.</summary>
    public const int MaxLength = 3000;

    /// <summary>Channel-independent neutralization: markup tokens removed, URLs defanged, broadcast mentions broken.</summary>
    public static string Neutralize(string text, int maxLength = MaxLength)
    {
        string value = GitHubTextSanitizer.StripInvisible(text);
        value = SlackMarkup().Replace(value, "");
        value = TeamsMention().Replace(value, "");
        value = Url().Replace(value, m => m.Groups[1].Value + "[:]//" + m.Groups[2].Value);
        value = Broadcast().Replace(value, "＠$1");
        return value.Length <= maxLength ? value : value[..maxLength];
    }

    /// <summary>For a Slack <c>plain_text</c> object (not parsed by Slack).</summary>
    public static string SlackPlain(string text) => Neutralize(text);

    /// <summary>For a Slack <c>mrkdwn</c> object: neutralized, then <c>&amp;</c>, <c>&lt;</c> and <c>&gt;</c> escaped.</summary>
    public static string SlackMrkdwn(string text) =>
        Neutralize(text).Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal);

    /// <summary>For a Teams TextBlock: neutralized, markdown control characters backslash-escaped, angle brackets replaced.</summary>
    public static string Teams(string text)
    {
        string value = Neutralize(text);
        var builder = new StringBuilder(value.Length + 16);
        foreach (char c in value)
        {
            if (c is '<') builder.Append('‹');
            else if (c is '>') builder.Append('›');
            else
            {
                if (c is '\\' or '*' or '_' or '[' or ']' or '(' or ')' or '#' or '`' or '~' or '|') builder.Append('\\');
                builder.Append(c);
            }
        }
        return builder.ToString();
    }

    [GeneratedRegex(@"<(?:[!@#]|https?:|mailto:|tel:)[^>]*>", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, 2000)]
    private static partial Regex SlackMarkup();

    [GeneratedRegex(@"<at\b[^>]*>[^<]*</at>", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, 2000)]
    private static partial Regex TeamsMention();

    [GeneratedRegex(@"\b([A-Za-z][A-Za-z0-9+.-]{1,15}):(?://|\\\\)([^\s]*)", RegexOptions.CultureInvariant, 2000)]
    private static partial Regex Url();

    [GeneratedRegex(@"[@＠](here|channel|everyone)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, 2000)]
    private static partial Regex Broadcast();
}
