using System.Globalization;
using System.Text;
using System.Text.Json;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Edge.Security.Verification;

namespace AutoDev.Edge.Tests.TestSupport;

/// <summary>Builds signed Slack requests with a clearly fake signing secret.</summary>
public static class TestSlack
{
    public const string SigningSecret = "test-signing-secret-not-real";
    public const string AppId = "A0TESTAPP";
    public const string TeamId = "T0TEST";
    public const string UserId = "U0CLICKER";
    public const string Channel = "C0CASES";
    public const string CardTs = "1793715525.001200";
    public const string ApproverOid = "6f1c2d3e-0000-4000-8000-00000000a001";

    public static readonly GateCardAction Card =
        new("AD-2026-000042", "case/AD-2026-000042/gate/1", 1, new string('a', 64), "nonce-1", DecisionKind.Approve, "A");

    public static SlackOptions Options() => new()
    {
        SigningSecret = SigningSecret,
        AllowedAppIds = [AppId],
        AllowedTeamIds = [TeamId],
        OwnBotIds = ["B0AUTODEV"],
    };

    /// <summary>A <c>block_actions</c> click on a gate button, as the form body Slack sends.</summary>
    public static byte[] BlockAction(GateCardAction card, string team = TeamId, string user = UserId, string appId = AppId)
    {
        string payload = JsonSerializer.Serialize(new
        {
            type = "block_actions",
            api_app_id = appId,
            team = new { id = team },
            user = new { id = user, team_id = team },
            container = new { type = "message", message_ts = CardTs, channel_id = Channel },
            trigger_id = "1111.2222.trigger",
            actions = new[] { new { action_id = "autodev.gate." + card.Decision.ToString().ToLowerInvariant(), value = card.ToJson(), action_ts = "1793715600.000100" } },
        });
        return Encoding.UTF8.GetBytes("payload=" + Uri.EscapeDataString(payload));
    }

    /// <summary>An <c>app_mention</c> event callback.</summary>
    public static byte[] Mention(string eventId, string text, string? threadTs = null, string? botId = null) =>
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            type = "event_callback",
            team_id = TeamId,
            api_app_id = AppId,
            event_id = eventId,
            @event = new { type = "app_mention", user = UserId, text, channel = Channel, ts = "1793715525.001300", thread_ts = threadTs, bot_id = botId },
        });

    /// <summary>The Slack signature headers for <paramref name="body"/> sent at <paramref name="at"/>.</summary>
    public static Dictionary<string, string> Headers(byte[] body, DateTimeOffset at, string secret = SigningSecret)
    {
        string timestamp = at.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [SlackRequestSignature.TimestampHeader] = timestamp,
            [SlackRequestSignature.SignatureHeader] = SlackRequestSignature.Compute(Encoding.UTF8.GetBytes(secret), timestamp, body),
        };
    }
}
