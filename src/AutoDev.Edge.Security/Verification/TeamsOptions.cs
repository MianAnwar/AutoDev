namespace AutoDev.Edge.Security.Verification;

/// <summary>
/// Teams bot settings shared by ingress and the approval signer (<c>AutoDev:Teams</c>, spec Sections 3.1 and 8.5).
/// </summary>
public sealed class TeamsOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "AutoDev:Teams";

    /// <summary>The Bot Framework OpenID metadata document.</summary>
    public const string DefaultMetadataUrl = "https://login.botframework.com/v1/.well-known/openidconfiguration";

    /// <summary>The Bot Connector token issuer.</summary>
    public const string DefaultIssuer = "https://api.botframework.com";

    /// <summary>The bot's Microsoft App ID: the required token audience.</summary>
    public string? AppId { get; set; }

    /// <summary>The OpenID metadata URL (signing keys and their endorsements).</summary>
    public string MetadataUrl { get; set; } = DefaultMetadataUrl;

    /// <summary>
    /// Accepted issuers; empty means <see cref="DefaultIssuer"/>.
    /// VERIFY(spec §3.1): a single-tenant Azure Bot (managed identity) may receive tokens issued by
    /// <c>https://sts.windows.net/{tenantId}/</c> or <c>https://login.microsoftonline.com/{tenantId}/v2.0</c>; add them here once confirmed.
    /// </summary>
    public List<string> Issuers { get; set; } = [];

    /// <summary>The Example organization tenant(s): <c>channelData.tenant.id</c> must be one of these.</summary>
    public List<string> AllowedTenantIds { get; set; } = [];

    /// <summary>
    /// Require the signing key's <c>endorsements</c> to contain the activity's <c>channelId</c>.
    /// VERIFY(spec §8.5): Bot Framework documents endorsements on its metadata keys; keep this on unless the metadata stops publishing them.
    /// </summary>
    public bool RequireEndorsement { get; set; } = true;

    /// <summary>The issuers actually accepted.</summary>
    public IReadOnlyList<string> EffectiveIssuers() => Issuers.Count > 0 ? Issuers : [DefaultIssuer];
}
