using System.Collections;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace AutoDev.Edge.Security.Verification;

/// <summary>The outcome of <see cref="BotFrameworkTokenValidator.ValidateAsync"/>; <see cref="Reason"/> is a stable code.</summary>
public sealed record BotTokenCheck(bool IsValid, string Reason, ClaimsIdentity? Identity)
{
    internal static BotTokenCheck Reject(string reason) => new(false, reason, null);
}

/// <summary>
/// Validates the Bot Connector JWT on Teams requests (spec Sections 3.2 and 8.5): RS256 signature against the keys in the
/// Bot Framework OpenID metadata, issuer, audience = the bot's App ID, lifetime with 5 minutes of skew, the
/// <c>serviceurl</c> claim against the activity's <c>serviceUrl</c>, and the signing key's channel endorsement.
/// Both ingress and the approval signer validate every Teams request themselves.
/// VERIFY(spec §8.5): the spec says the Teams SDK validates the token; Microsoft.Teams.Apps 2.2.1 exposes no standalone
/// validator outside its ASP.NET plugin, so this follows the Bot Framework authentication rules directly. Re-check the
/// rules (issuers for single-tenant bots, endorsements, <c>serviceurl</c>) against the current Bot Connector documentation.
/// </summary>
public sealed class BotFrameworkTokenValidator(IConfigurationManager<OpenIdConnectConfiguration> metadata, TeamsOptions options, TimeProvider time)
{
    private static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(5);
    private readonly JsonWebTokenHandler _handler = new() { MapInboundClaims = false };

    /// <summary>Validates <paramref name="authorizationHeader"/> for an activity from <paramref name="serviceUrl"/> on <paramref name="channelId"/>.</summary>
    public async Task<BotTokenCheck> ValidateAsync(string? authorizationHeader, string? serviceUrl, string? channelId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(options.AppId)) throw new InvalidOperationException("AutoDev:Teams:AppId is not configured");
        if (authorizationHeader is null || !authorizationHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return BotTokenCheck.Reject("missing_token");
        if (string.IsNullOrEmpty(serviceUrl) || string.IsNullOrEmpty(channelId)) return BotTokenCheck.Reject("missing_activity_fields");

        string token = authorizationHeader["Bearer ".Length..].Trim();
        OpenIdConnectConfiguration config = await metadata.GetConfigurationAsync(cancellationToken).ConfigureAwait(false);
        var parameters = new TokenValidationParameters
        {
            ValidIssuers = options.EffectiveIssuers(),
            ValidAudience = options.AppId,
            IssuerSigningKeys = config.SigningKeys,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            RequireSignedTokens = true,
            RequireExpirationTime = true,
            ValidateLifetime = true,
            LifetimeValidator = ValidateLifetime,
        };
        TokenValidationResult result = await _handler.ValidateTokenAsync(token, parameters).ConfigureAwait(false);
        if (!result.IsValid || result.SecurityToken is not JsonWebToken jwt) return BotTokenCheck.Reject("invalid_token");

        string? claimed = jwt.TryGetPayloadValue("serviceurl", out string? value) ? value : null;
        if (claimed is null || !string.Equals(claimed.TrimEnd('/'), serviceUrl.TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
            return BotTokenCheck.Reject("service_url_mismatch");
        if (options.RequireEndorsement && !IsEndorsed(config, jwt.Kid, channelId)) return BotTokenCheck.Reject("key_not_endorsed");
        return new BotTokenCheck(true, "ok", result.ClaimsIdentity);
    }

    private bool ValidateLifetime(DateTime? notBefore, DateTime? expires, SecurityToken token, TokenValidationParameters parameters)
    {
        DateTime now = time.GetUtcNow().UtcDateTime;
        if (expires is null || now > expires.Value.ToUniversalTime() + ClockSkew) return false;
        return notBefore is null || now + ClockSkew >= notBefore.Value.ToUniversalTime();
    }

    private static bool IsEndorsed(OpenIdConnectConfiguration config, string? keyId, string channelId)
    {
        JsonWebKey? key = config.JsonWebKeySet?.Keys.FirstOrDefault(k => string.Equals(k.Kid, keyId, StringComparison.Ordinal));
        if (key is null || !key.AdditionalData.TryGetValue("endorsements", out object? endorsements)) return false;
        return Endorsements(endorsements).Contains(channelId, StringComparer.Ordinal);
    }

    private static IEnumerable<string> Endorsements(object? value) => value switch
    {
        string single => [single],
        JsonElement { ValueKind: JsonValueKind.Array } array => array.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!),
        IEnumerable items => items.Cast<object?>().Select(i => i?.ToString()).OfType<string>(),
        _ => [],
    };
}
