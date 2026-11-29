using AutoDev.Contracts.Model;

namespace AutoDev.Activities.Integrations.Chat;

/// <summary>Options bound from <c>AutoDev:Chat</c> (spec Sections 2.4, 6.5, 8.6 and 10.5). Tokens come from Key Vault, never from here.</summary>
public sealed class ChatOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "AutoDev:Chat";

    /// <summary><c>Fake</c> (records posts) or <c>Live</c> (Slack and Teams). Defaults by mode: Local is Fake, Production is Live.</summary>
    public string? Channels { get; set; }

    /// <summary>The portal base URL; the only host chat links may point at (Section 6.5).</summary>
    public Uri PortalBaseUrl { get; set; } = new("https://autodev.ssi.invalid/");

    /// <summary>The platform of <c>#autodev-ops</c>.</summary>
    public ChatPlatform OpsPlatform { get; set; } = ChatPlatform.Slack;

    /// <summary>The <c>#autodev-ops</c> channel (Slack channel ID or Teams conversation ID).</summary>
    public string OpsChannel { get; set; } = "";

    /// <summary>The <c>#autodev-shadow</c> channel per platform (L0 output, Section 8.3).</summary>
    public Dictionary<ChatPlatform, string> ShadowChannels { get; set; } = [];

    /// <summary>The Slack bot token (Local only: user-secrets); Production reads <see cref="SlackBotTokenSecret"/> from Key Vault.</summary>
    public string? SlackBotToken { get; set; }

    /// <summary>The Key Vault secret URI of the Slack bot token.</summary>
    public Uri? SlackBotTokenSecret { get; set; }

    /// <summary>The Bot Framework service URL for proactive Teams messages, for example <c>https://smba.trafficmanager.net/amer/</c>.</summary>
    public Uri? TeamsServiceUrl { get; set; }

    /// <summary>The bot's Microsoft App ID (the <c>bot</c> account in proactive 1:1 conversations).</summary>
    public string? TeamsBotId { get; set; }

    /// <summary>The Example organization Entra tenant ID (Teams proactive messages; Section 8.5).</summary>
    public string? TeamsTenantId { get; set; }
}
