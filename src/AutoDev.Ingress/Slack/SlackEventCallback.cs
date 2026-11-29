using System.Text.Json;
using AutoDev.Edge.Security.Verification;

namespace AutoDev.Ingress.Slack;

/// <summary>
/// The routing fields of a Slack Events API request: the <c>url_verification</c> challenge, or an <c>event_callback</c>.
/// <see cref="Text"/> is read only to recognise a thread command; it is never logged or stored outside <c>restricted</c>.
/// </summary>
public sealed record SlackEventCallback(
    string Type,
    string? Challenge,
    string? EventId,
    string? TeamId,
    string? AppId,
    string? EnterpriseId,
    string? EventType,
    string? User,
    string? BotId,
    string? EventAppId,
    string? Channel,
    string? Ts,
    string? ThreadTs,
    string? Text)
{
    /// <summary>Parses an Events API body; null when it is not JSON with a <c>type</c>.</summary>
    public static SlackEventCallback? Parse(ReadOnlySpan<byte> rawBody)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(rawBody.ToArray());
            JsonElement root = document.RootElement;
            string? type = Json.Text(root, "type");
            if (type is null) return null;
            JsonElement evt = root.TryGetProperty("event", out JsonElement e) && e.ValueKind == JsonValueKind.Object ? e : default;
            string? Event(string name) => evt.ValueKind == JsonValueKind.Object ? Json.Text(evt, name) : null;
            return new SlackEventCallback(type, Json.Text(root, "challenge"), Json.Text(root, "event_id"), Json.Text(root, "team_id"),
                Json.Text(root, "api_app_id"), Json.Text(root, "enterprise_id"), Event("type"), Event("user"), Event("bot_id"), Event("app_id"),
                Event("channel"), Event("ts"), Event("thread_ts"), Event("text"));
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
