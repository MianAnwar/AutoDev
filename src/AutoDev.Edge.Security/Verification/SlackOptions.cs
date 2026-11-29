using System.Text;

namespace AutoDev.Edge.Security.Verification;

/// <summary>
/// Slack app settings shared by ingress and the approval signer (<c>AutoDev:Slack</c>, spec Sections 3.2 and 8.5). Secrets
/// come from Key Vault in production and user-secrets locally, never from appsettings. Empty allowlists deny everything.
/// </summary>
public sealed class SlackOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "AutoDev:Slack";

    /// <summary>The app's signing secret (v0 request signing).</summary>
    public string? SigningSecret { get; set; }

    /// <summary>The bot token: <c>users.info</c> lookups and the synchronous <c>views.open</c> comment modal.</summary>
    public string? BotToken { get; set; }

    /// <summary>Allowlisted <c>api_app_id</c> values.</summary>
    public List<string> AllowedAppIds { get; set; } = [];

    /// <summary>Allowlisted workspace IDs (<c>team.id</c>).</summary>
    public List<string> AllowedTeamIds { get; set; } = [];

    /// <summary>Allowlisted Enterprise Grid IDs (<c>enterprise.id</c>); a request from an allowlisted grid passes the team check.</summary>
    public List<string> AllowedEnterpriseIds { get; set; } = [];

    /// <summary>Every AutoDev app ID in every environment: their events are always dropped.</summary>
    public List<string> OwnAppIds { get; set; } = [];

    /// <summary>Every AutoDev bot ID and bot user ID in every environment: their events are always dropped.</summary>
    public List<string> OwnBotIds { get; set; } = [];

    /// <summary>Other bots whose events are accepted; every other bot is dropped.</summary>
    public List<string> AllowedBotIds { get; set; } = [];

    /// <summary>The signing secret as bytes; empty when unset (verification then throws).</summary>
    public byte[] SigningSecretBytes() => Encoding.UTF8.GetBytes(SigningSecret ?? "");

    /// <summary>True when the app, and the workspace or grid, are allowlisted.</summary>
    public bool IsAllowedSource(string? appId, string? teamId, string? enterpriseId) =>
        appId is not null && AllowedAppIds.Contains(appId, StringComparer.Ordinal)
        && ((teamId is not null && AllowedTeamIds.Contains(teamId, StringComparer.Ordinal))
            || (enterpriseId is not null && AllowedEnterpriseIds.Contains(enterpriseId, StringComparer.Ordinal)));

    /// <summary>True when an event must be dropped because a bot sent it: AutoDev's own apps and bots always, others unless allowlisted.</summary>
    public bool IsDroppedBot(string? botId, string? appId, string? userId)
    {
        if (appId is not null && OwnAppIds.Contains(appId, StringComparer.Ordinal)) return true;
        if (botId is not null && OwnBotIds.Contains(botId, StringComparer.Ordinal)) return true;
        if (userId is not null && OwnBotIds.Contains(userId, StringComparer.Ordinal)) return true;
        return botId is not null && !AllowedBotIds.Contains(botId, StringComparer.Ordinal);
    }
}
