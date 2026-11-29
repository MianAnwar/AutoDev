using System.Text.Json.Nodes;

namespace AutoDev.Activities.Integrations.Chat;

/// <summary>
/// Renders a <see cref="ChatCard"/> as an Adaptive Card 1.5 (spec Sections 2.4 and 8.5): escaped TextBlocks, a FactSet,
/// <c>Input.Text</c> for request-changes comments, and an ActionSet of <c>Action.Execute</c> buttons with an
/// <c>Action.Submit</c> fallback. URLs are only the code-built portal links (<c>Action.OpenUrl</c>).
/// </summary>
public sealed class AdaptiveCardRenderer(string allowedLinkHost)
{
    /// <summary>The Adaptive Card content.</summary>
    public JsonObject Render(ChatCard card)
    {
        var body = new JsonArray { Text(card.Headline, bold: true) };
        foreach (string line in card.Lines) body.Add(Text(line));
        if (card.Facts.Count > 0)
        {
            body.Add(new JsonObject
            {
                ["type"] = "FactSet",
                ["facts"] = new JsonArray([.. card.Facts.Select(f => (JsonNode)new JsonObject { ["title"] = ChatText.Teams(f.Label), ["value"] = ChatText.Teams(f.Value) })]),
            });
        }
        if (card.CommentInput)
        {
            body.Add(new JsonObject
            {
                ["type"] = "Input.Text", ["id"] = "comment", ["isMultiline"] = true, ["maxLength"] = 2000,
                ["placeholder"] = "Comment (required to request changes)",
            });
        }
        var actions = new JsonArray([.. card.Actions.Select(Execute)]);
        foreach (CardLink link in card.Links)
            actions.Add(new JsonObject { ["type"] = "Action.OpenUrl", ["title"] = ChatText.Neutralize(link.Label), ["url"] = CardLinks.Check(link, allowedLinkHost).AbsoluteUri });
        if (actions.Count > 0) body.Add(new JsonObject { ["type"] = "ActionSet", ["actions"] = actions });
        var footer = Text(card.Footer);
        footer["isSubtle"] = true;
        footer["size"] = "Small";
        body.Add(footer);

        return new JsonObject
        {
            ["type"] = "AdaptiveCard",
            ["$schema"] = "http://adaptivecards.io/schemas/adaptive-card.json",
            ["version"] = "1.5",
            ["body"] = body,
        };
    }

    private static JsonNode Execute(CardAction action)
    {
        // The data is exactly the GateCardAction JSON (Section 8.5); the Action.Submit fallback adds the verb.
        JsonObject Data(bool withVerb)
        {
            var data = JsonNode.Parse(action.Value.ToJson())!.AsObject();
            if (withVerb) data["verb"] = action.Id;
            return data;
        }

        string title = ChatText.Neutralize(action.Label);
        var execute = new JsonObject
        {
            ["type"] = "Action.Execute",
            ["title"] = title,
            ["verb"] = action.Id,
            ["data"] = Data(withVerb: false),
            ["fallback"] = new JsonObject { ["type"] = "Action.Submit", ["title"] = title, ["data"] = Data(withVerb: true) },
        };
        if (action.Style != CardActionStyle.Default) execute["style"] = action.Style == CardActionStyle.Primary ? "positive" : "destructive";
        return execute;
    }

    private static JsonObject Text(string text, bool bold = false)
    {
        var block = new JsonObject { ["type"] = "TextBlock", ["text"] = ChatText.Teams(text), ["wrap"] = true };
        if (bold) block["weight"] = "Bolder";
        return block;
    }
}
