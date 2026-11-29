using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AutoDev.Activities.Integrations.Ingest;

/// <summary>
/// Extracts the human-written text from a raw inbound body (spec Sections 3.1 and 6.4): the Slack event <c>text</c>,
/// the Teams activity <c>text</c> (HTML stripped, <c>&lt;at&gt;</c> mentions dropped), a GitHub comment <c>body</c>, or a
/// portal submission. A body that is not JSON is treated as plain text.
/// </summary>
public static partial class RawMessageText
{
    /// <summary>
    /// The text of <paramref name="body"/> from <paramref name="source"/> (<c>slack</c>, <c>teams</c>, <c>github</c>,
    /// <c>portal</c>); with no source the shape of the body decides.
    /// </summary>
    public static string Extract(string? source, ReadOnlySpan<byte> body)
    {
        string raw = Encoding.UTF8.GetString(body);
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(raw);
        }
        catch (JsonException)
        {
            return raw;
        }
        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return raw;
            return (source ?? DetectSource(root)) switch
            {
                "slack" => SlackText(root),
                "teams" => TeamsText(root),
                "github" => First(root, ["comment", "body"], ["review", "body"], ["body"]),
                _ => First(root, ["text"], ["comment"], ["body"]),
            };
        }
    }

    private static string DetectSource(JsonElement root) =>
        root.TryGetProperty("event", out _) || root.TryGetProperty("team_id", out _) ? "slack"
        : root.TryGetProperty("channelId", out _) || root.TryGetProperty("conversation", out _) ? "teams"
        : root.TryGetProperty("comment", out _) || root.TryGetProperty("review", out _) ? "github"
        : "portal";

    private static string SlackText(JsonElement root)
    {
        string text = First(root, ["event", "text"], ["message", "text"], ["view", "state", "values"], ["text"]);
        // Slack sends user mentions as <@U123>; they identify people, so they are reduced to a neutral marker.
        return SlackMention().Replace(WebUtility.HtmlDecode(text), "@user");
    }

    private static string TeamsText(JsonElement root)
    {
        string html = First(root, ["text"], ["value", "comment"]);
        string withoutMentions = TeamsMention().Replace(html, "");
        string withBreaks = Breaks().Replace(withoutMentions, "\n");
        return WebUtility.HtmlDecode(Tags().Replace(withBreaks, "")).Trim();
    }

    private static string First(JsonElement root, params string[][] paths)
    {
        foreach (string[] path in paths)
        {
            JsonElement current = root;
            bool found = true;
            foreach (string segment in path)
            {
                if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(segment, out current))
                {
                    found = false;
                    break;
                }
            }
            if (found && current.ValueKind == JsonValueKind.String) return current.GetString() ?? "";
        }
        return "";
    }

    [GeneratedRegex(@"<@[A-Z0-9]+(?:\|[^>]*)?>", RegexOptions.CultureInvariant, 2000)]
    private static partial Regex SlackMention();

    [GeneratedRegex(@"<at>[^<]*</at>", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, 2000)]
    private static partial Regex TeamsMention();

    [GeneratedRegex(@"<br\s*/?>|</p>|</div>", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, 2000)]
    private static partial Regex Breaks();

    [GeneratedRegex(@"<[^>]+>", RegexOptions.CultureInvariant, 2000)]
    private static partial Regex Tags();
}
