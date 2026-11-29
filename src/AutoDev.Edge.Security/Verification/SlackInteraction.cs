using System.Text;
using System.Text.Json;
using AutoDev.Contracts.Gates;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Primitives;

namespace AutoDev.Edge.Security.Verification;

/// <summary>
/// The routing fields of a Slack interactivity request (<c>payload=</c> form body): <c>block_actions</c> on a gate card, or
/// the <c>view_submission</c> of the Request changes comment modal. Only IDs are read; typed comment text stays in the raw
/// body, which is stored only in <c>restricted</c>.
/// </summary>
/// <param name="MessageTs">The clicked card's <c>ts</c>; for a modal submission, the card's <c>ts</c> carried in <c>private_metadata</c>.</param>
/// <param name="ActionId">The button's <c>action_id</c>, or the modal's <c>callback_id</c>.</param>
/// <param name="ActionTs">The click's <c>action_ts</c>, or the modal's view ID (Section 10.4 interaction key).</param>
public sealed record SlackInteraction(
    string Type,
    string? AppId,
    string? TeamId,
    string? EnterpriseId,
    string? UserId,
    string? Channel,
    string? MessageTs,
    string? ActionId,
    string? ActionTs,
    string? TriggerId,
    GateCardAction? Card)
{
    public const string BlockActions = "block_actions";
    public const string ViewSubmission = "view_submission";

    /// <summary>True for a click on an AutoDev gate button or a submission of the AutoDev comment modal.</summary>
    public bool IsGateInteraction =>
        Card is not null
        && ((Type == BlockActions && ActionId?.StartsWith(GateCardAction.SlackActionPrefix, StringComparison.Ordinal) == true)
            || (Type == ViewSubmission && ActionId == GateCardAction.SlackCommentCallbackId));

    /// <summary>Parses the form body; null when it is not an interactivity payload.</summary>
    public static SlackInteraction? Parse(ReadOnlySpan<byte> rawBody)
    {
        Dictionary<string, StringValues> form = QueryHelpers.ParseQuery(Encoding.UTF8.GetString(rawBody));
        if (!form.TryGetValue("payload", out StringValues payload) || payload.Count != 1) return null;
        try
        {
            using JsonDocument document = JsonDocument.Parse(payload[0]!);
            return FromJson(document.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static SlackInteraction? FromJson(JsonElement root)
    {
        string? type = Json.Text(root, "type");
        if (type is null) return null;
        string? appId = Json.Text(root, "api_app_id");
        string? teamId = Json.Text(root, "team", "id");
        string? enterpriseId = Json.Text(root, "enterprise", "id");
        string? userId = Json.Text(root, "user", "id");

        if (type == ViewSubmission && root.TryGetProperty("view", out JsonElement view))
        {
            ModalMetadata? metadata = ModalMetadata.Parse(Json.Text(view, "private_metadata"));
            return new SlackInteraction(type, appId, teamId, enterpriseId, userId, metadata?.Channel, metadata?.MessageTs,
                Json.Text(view, "callback_id"), Json.Text(view, "id"), null, metadata?.Card);
        }

        JsonElement action = root.TryGetProperty("actions", out JsonElement actions) && actions.ValueKind == JsonValueKind.Array
            && actions.GetArrayLength() > 0 ? actions[0] : default;
        GateCardAction? card = action.ValueKind == JsonValueKind.Object && GateCardAction.TryParse(Json.Text(action, "value"), out GateCardAction? parsed)
            ? parsed
            : null;
        return new SlackInteraction(type, appId, teamId, enterpriseId, userId,
            Json.Text(root, "container", "channel_id") ?? Json.Text(root, "channel", "id"),
            Json.Text(root, "container", "message_ts") ?? Json.Text(root, "message", "ts"),
            action.ValueKind == JsonValueKind.Object ? Json.Text(action, "action_id") : null,
            action.ValueKind == JsonValueKind.Object ? Json.Text(action, "action_ts") : null,
            Json.Text(root, "trigger_id"), card);
    }
}

/// <summary>The comment modal's <c>private_metadata</c>: the clicked card action and the card copy it came from.</summary>
public sealed record ModalMetadata(GateCardAction Card, string Channel, string MessageTs)
{
    /// <summary>The JSON stored in <c>private_metadata</c> (IDs only; Slack caps it at 3,000 characters).</summary>
    public string ToJson() => JsonSerializer.Serialize(new { card = Card, channel = Channel, messageTs = MessageTs });

    /// <summary>Parses <c>private_metadata</c>; null when absent or malformed.</summary>
    public static ModalMetadata? Parse(string? json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            return root.TryGetProperty("card", out JsonElement card) && GateCardAction.TryParse(card, out GateCardAction? action)
                && Json.Text(root, "channel") is { } channel && Json.Text(root, "messageTs") is { } ts
                ? new ModalMetadata(action, channel, ts)
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
