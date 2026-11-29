using System.Text.Json.Nodes;
using AutoDev.Activities.Integrations.Chat;

namespace AutoDev.Activities.Integrations.Jira;

/// <summary>
/// Minimal Atlassian Document Format builders. ADF text nodes are not parsed as markup, and every text is neutralized
/// (no mentions, no clickable URLs); links exist only as code-built <c>link</c> marks.
/// </summary>
public static class Adf
{
    /// <summary>A document of paragraphs; each paragraph is a list of text runs.</summary>
    public static JsonObject Doc(params JsonObject[] paragraphs) =>
        new() { ["type"] = "doc", ["version"] = 1, ["content"] = new JsonArray([.. paragraphs]) };

    /// <summary>A paragraph of runs.</summary>
    public static JsonObject Paragraph(params JsonObject[] runs) => new() { ["type"] = "paragraph", ["content"] = new JsonArray([.. runs]) };

    /// <summary>Neutralized text.</summary>
    public static JsonObject Text(string text) => new() { ["type"] = "text", ["text"] = ChatText.Neutralize(text) };

    /// <summary>A Jira mention of <paramref name="accountId"/>, an Atlassian account ID from the principal directory.</summary>
    public static JsonObject Mention(string accountId) => new() { ["type"] = "mention", ["attrs"] = new JsonObject { ["id"] = accountId } };

    /// <summary>A code-built link.</summary>
    public static JsonObject Link(string label, Uri url) => new()
    {
        ["type"] = "text",
        ["text"] = label,
        ["marks"] = new JsonArray(new JsonObject { ["type"] = "link", ["attrs"] = new JsonObject { ["href"] = url.AbsoluteUri } }),
    };
}
