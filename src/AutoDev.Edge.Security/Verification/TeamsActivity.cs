using System.Text.Json;
using AutoDev.Contracts.Gates;

namespace AutoDev.Edge.Security.Verification;

/// <summary>
/// The routing fields of a Bot Framework activity posted to <c>/api/messages</c> (spec Sections 7.1 and 8.5). <see cref="Text"/>
/// is read only to recognise thread commands at ingress; it is never logged or stored outside <c>restricted</c>.
/// </summary>
/// <param name="ConversationId">The conversation ID without its <c>;messageid=</c> suffix (the channel part of the thread key).</param>
/// <param name="ThreadId">The root activity ID of the channel thread.</param>
public sealed record TeamsActivity(
    string Type,
    string? Name,
    string? Id,
    string? ServiceUrl,
    string? ChannelId,
    string? FromId,
    string? FromAadObjectId,
    string? FromRole,
    string? RecipientId,
    string? ConversationId,
    string? ThreadId,
    string? TenantId,
    string? ReplyToId,
    bool MentionsRecipient,
    string? Text,
    GateCardAction? Card)
{
    /// <summary>True for an <c>Action.Execute</c> invoke from an AutoDev gate card.</summary>
    public bool IsGateAction => Type == "invoke" && Name == GateCardAction.TeamsInvokeName && Card is not null;

    /// <summary>Parses an activity; null when the body is not an activity.</summary>
    public static TeamsActivity? Parse(ReadOnlySpan<byte> rawBody)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(rawBody.ToArray());
            JsonElement root = document.RootElement;
            string? type = Json.Text(root, "type");
            if (type is null) return null;

            string? conversation = Json.Text(root, "conversation", "id");
            (string? channelPart, string? thread) = SplitConversation(conversation, Json.Text(root, "id"));
            string? recipient = Json.Text(root, "recipient", "id");
            GateCardAction? card = root.TryGetProperty("value", out JsonElement value) && value.ValueKind == JsonValueKind.Object
                && value.TryGetProperty("action", out JsonElement action) && action.ValueKind == JsonValueKind.Object
                && action.TryGetProperty("data", out JsonElement data) && GateCardAction.TryParse(data, out GateCardAction? parsed)
                ? parsed
                : null;
            return new TeamsActivity(type, Json.Text(root, "name"), Json.Text(root, "id"), Json.Text(root, "serviceUrl"),
                Json.Text(root, "channelId"), Json.Text(root, "from", "id"), Json.Text(root, "from", "aadObjectId"),
                Json.Text(root, "from", "role"), recipient, channelPart, thread,
                Json.Text(root, "channelData", "tenant", "id") ?? Json.Text(root, "conversation", "tenantId"),
                Json.Text(root, "replyToId"), MentionsBot(root, recipient), Json.Text(root, "text"), card);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Splits <c>19:...@thread.tacv2;messageid=1700000000000</c> into the channel conversation and the root message ID; a
    /// conversation without the suffix is its own thread, rooted at this activity.
    /// VERIFY(spec §7.1): the <c>;messageid=</c> form for channel thread replies and root posts in Teams.
    /// </summary>
    public static (string? Conversation, string? Thread) SplitConversation(string? conversationId, string? activityId)
    {
        if (conversationId is null) return (null, null);
        const string marker = ";messageid=";
        int at = conversationId.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        return at < 0 ? (conversationId, activityId) : (conversationId[..at], conversationId[(at + marker.Length)..]);
    }

    private static bool MentionsBot(JsonElement root, string? recipientId)
    {
        if (recipientId is null || !root.TryGetProperty("entities", out JsonElement entities) || entities.ValueKind != JsonValueKind.Array) return false;
        return entities.EnumerateArray().Any(e => Json.Text(e, "type") == "mention" && Json.Text(e, "mentioned", "id") == recipientId);
    }
}
