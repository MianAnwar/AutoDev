using System.Text.Json.Nodes;

namespace AutoDev.Activities.Integrations.Chat;

/// <summary>
/// Renders a <see cref="ChatCard"/> as Slack Block Kit (spec Sections 2.4 and 9.1). Card text goes into
/// <c>plain_text</c> objects, which Slack does not parse; the headline and footer use escaped <c>mrkdwn</c>; the only
/// link markup is the code-built portal link.
/// </summary>
public sealed class SlackBlockKitRenderer(string allowedLinkHost)
{
    /// <summary>The <c>{text, blocks}</c> payload of <c>chat.postMessage</c> and <c>chat.update</c>.</summary>
    public JsonObject Render(ChatCard card)
    {
        var blocks = new JsonArray { Section(Mrkdwn($"*{ChatText.SlackMrkdwn(card.Headline)}*")) };
        foreach (string line in card.Lines) blocks.Add(Section(Plain(line)));
        foreach (CardFact[] chunk in card.Facts.Chunk(10))
            blocks.Add(new JsonObject { ["type"] = "section", ["fields"] = new JsonArray([.. chunk.Select(f => (JsonNode)Plain($"{f.Label}: {f.Value}"))]) });
        if (card.Actions.Count > 0)
            blocks.Add(new JsonObject { ["type"] = "actions", ["block_id"] = "autodev_actions", ["elements"] = new JsonArray([.. card.Actions.Select(Button)]) });

        string links = string.Concat(card.Links.Select(l => $" | <{CardLinks.Check(l, allowedLinkHost).AbsoluteUri}|{ChatText.SlackMrkdwn(l.Label)}>"));
        blocks.Add(new JsonObject { ["type"] = "context", ["elements"] = new JsonArray(Mrkdwn(ChatText.SlackMrkdwn(card.Footer) + links)) });
        return new JsonObject { ["text"] = ChatText.SlackPlain(card.Headline), ["blocks"] = blocks };
    }

    private static JsonNode Button(CardAction action)
    {
        var button = new JsonObject
        {
            ["type"] = "button",
            ["action_id"] = action.Id,
            ["text"] = Plain(action.Label),
            ["value"] = action.Value.ToJson(),
        };
        if (action.Style != CardActionStyle.Default) button["style"] = action.Style == CardActionStyle.Primary ? "primary" : "danger";
        return button;
    }

    private static JsonObject Section(JsonObject text) => new() { ["type"] = "section", ["text"] = text };

    private static JsonObject Plain(string text) => new() { ["type"] = "plain_text", ["text"] = ChatText.SlackPlain(text), ["emoji"] = false };

    private static JsonObject Mrkdwn(string escaped) => new() { ["type"] = "mrkdwn", ["text"] = escaped, ["verbatim"] = true };
}
