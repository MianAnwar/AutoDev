using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace AutoDev.Edge.Security.Verification;

/// <summary>A verified portal sign-in (spec Section 8.5: <c>oid</c>, with <c>auth_time</c>, <c>acrs</c> and <c>amr</c> recorded).</summary>
public sealed record PortalIdentity(string Oid, string? TenantId, DateTimeOffset? AuthTime, IReadOnlyList<string> AuthMethods, IReadOnlyList<string> AuthContexts)
{
    /// <summary>
    /// Step-up (spec Sections 3.2 and 8.4): an MFA sign-in within <paramref name="maxAge"/> that satisfied the Conditional
    /// Access authentication context <paramref name="authContext"/>.
    /// </summary>
    public bool HasStepUp(string authContext, TimeSpan maxAge, DateTimeOffset now) =>
        AuthTime is { } at && at <= now + TimeSpan.FromMinutes(1) && now - at <= maxAge
        && AuthContexts.Contains(authContext, StringComparer.Ordinal)
        && AuthMethods.Contains("mfa", StringComparer.Ordinal);
}

/// <summary>The outcome of <see cref="PortalTokenValidator.ValidateAsync"/>; <see cref="Reason"/> is a stable code.</summary>
public sealed record PortalTokenCheck(bool IsValid, string Reason, PortalIdentity? Identity);

/// <summary>Signing keys and issuers accepted for portal ID tokens.</summary>
public sealed record PortalKeySet(IReadOnlyList<SecurityKey> Keys, IReadOnlyList<string> Issuers, string Algorithm);

/// <summary>Where portal ID token keys come from: Entra metadata in Production, a development key in Local mode.</summary>
public interface IPortalTokenKeys
{
    /// <summary>The current key set.</summary>
    Task<PortalKeySet> GetAsync(CancellationToken cancellationToken = default);
}

/// <summary>Entra OpenID metadata for the portal tenant (RS256).</summary>
public sealed class EntraPortalTokenKeys(IConfigurationManager<OpenIdConnectConfiguration> metadata) : IPortalTokenKeys
{
    /// <inheritdoc />
    public async Task<PortalKeySet> GetAsync(CancellationToken cancellationToken = default)
    {
        OpenIdConnectConfiguration config = await metadata.GetConfigurationAsync(cancellationToken).ConfigureAwait(false);
        return new PortalKeySet(config.SigningKeys.ToList(), [config.Issuer], SecurityAlgorithms.RsaSha256);
    }
}

/// <summary>Local mode only: development ID tokens signed with a shared HMAC key (see <see cref="LocalDevIdTokens"/>).</summary>
public sealed class LocalDevPortalTokenKeys(byte[] key) : IPortalTokenKeys
{
    /// <inheritdoc />
    public Task<PortalKeySet> GetAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new PortalKeySet([new SymmetricSecurityKey(key)], [PortalIdentityOptions.LocalDevIssuer], SecurityAlgorithms.HmacSha256));
}

/// <summary>
/// Verifies the portal's OIDC ID token itself (spec Sections 4.6 and 8.5): signature, issuer, audience = the portal client
/// ID, and lifetime, then reads <c>oid</c>, <c>tid</c>, <c>auth_time</c>, <c>amr</c> and <c>acrs</c>. A guest account
/// (<see cref="GuestAccounts"/>) is invalid with reason <see cref="GuestReason"/>.
/// </summary>
public sealed class PortalTokenValidator(IPortalTokenKeys keys, PortalIdentityOptions options, TimeProvider time)
{
    /// <summary>The <see cref="PortalTokenCheck.Reason"/> of a guest account's token.</summary>
    public const string GuestReason = "guest";

    private static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(1);
    private readonly JsonWebTokenHandler _handler = new() { MapInboundClaims = false };

    /// <summary>Validates <paramref name="idToken"/>.</summary>
    public async Task<PortalTokenCheck> ValidateAsync(string? idToken, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(options.ClientId)) throw new InvalidOperationException("AutoDev:Portal:Oidc:ClientId is not configured");
        if (string.IsNullOrEmpty(idToken)) return new(false, "missing_token", null);
        PortalKeySet keySet = await keys.GetAsync(cancellationToken).ConfigureAwait(false);
        var parameters = new TokenValidationParameters
        {
            ValidIssuers = keySet.Issuers,
            ValidAudience = options.ClientId,
            IssuerSigningKeys = keySet.Keys,
            ValidAlgorithms = [keySet.Algorithm],
            RequireSignedTokens = true,
            RequireExpirationTime = true,
            ValidateLifetime = true,
            LifetimeValidator = (notBefore, expires, _, _) =>
            {
                DateTime now = time.GetUtcNow().UtcDateTime;
                return expires is { } exp && now <= exp.ToUniversalTime() + ClockSkew
                    && (notBefore is null || now + ClockSkew >= notBefore.Value.ToUniversalTime());
            },
        };
        TokenValidationResult result = await _handler.ValidateTokenAsync(idToken, parameters).ConfigureAwait(false);
        if (!result.IsValid || result.SecurityToken is not JsonWebToken jwt) return new(false, "invalid_token", null);
        if (!jwt.TryGetPayloadValue("oid", out string? oid) || string.IsNullOrEmpty(oid)) return new(false, "missing_oid", null);
        // Guests are ineligible (spec Section 8.5); the portal also refuses them at sign-in.
        if (GuestAccounts.IsGuest(jwt.Claims)) return new(false, GuestReason, null);

        string? tenantId = jwt.TryGetPayloadValue("tid", out string? tid) ? tid : null;
        DateTimeOffset? authTime = jwt.TryGetPayloadValue("auth_time", out long seconds) ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;
        return new(true, "ok", new PortalIdentity(oid, tenantId, authTime, Values(jwt, "amr"), Values(jwt, "acrs")));
    }

    private static IReadOnlyList<string> Values(JsonWebToken jwt, string claim) =>
        jwt.Claims.Where(c => c.Type == claim).Select(c => c.Value).Distinct(StringComparer.Ordinal).ToList();
}

/// <summary>
/// Local mode only: mints development ID tokens for the portal's labeled dev sign-in, so the approval signer's portal
/// path runs the same verification code as in Production. Never registered in Production.
/// </summary>
public static class LocalDevIdTokens
{
    /// <summary>Creates an HS256 ID token for <paramref name="oid"/>.</summary>
    /// <param name="extraClaims">Further claims, for example <c>acct</c> (tests of guest rejection).</param>
    public static string Create(byte[] key, string audience, string oid, DateTimeOffset now, DateTimeOffset? authTime,
        IEnumerable<string> authMethods, IEnumerable<string> authContexts, TimeSpan lifetime, IReadOnlyDictionary<string, object>? extraClaims = null)
    {
        var claims = new Dictionary<string, object>
        {
            ["oid"] = oid,
            ["tid"] = "local",
            ["amr"] = authMethods.ToArray(),
            ["acrs"] = authContexts.ToArray(),
        };
        foreach ((string name, object value) in extraClaims ?? new Dictionary<string, object>()) claims[name] = value;
        if (authTime is { } at) claims["auth_time"] = at.ToUnixTimeSeconds();
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = PortalIdentityOptions.LocalDevIssuer,
            Audience = audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = (now + lifetime).UtcDateTime,
            Claims = claims,
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256),
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }
}
