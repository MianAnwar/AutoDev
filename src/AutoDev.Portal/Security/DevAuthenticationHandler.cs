using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace AutoDev.Portal.Security;

/// <summary>
/// LOCAL DEVELOPMENT AUTHENTICATION. Signs every request in as <see cref="PortalOptions.DevUser"/> with a fresh MFA step-up.
/// Registered only when <c>AutoDev:Mode=Local</c>; the layout shows a banner whenever it is active. Production uses Entra OIDC.
/// </summary>
public sealed class DevAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder,
    IOptions<PortalOptions> portal, TimeProvider time) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    /// <summary>The scheme name.</summary>
    public const string SchemeName = "LocalDev";

    /// <inheritdoc />
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        DevUserOptions user = portal.Value.DevUser;
        var claims = new List<Claim>
        {
            new(PortalClaims.ObjectId, user.Oid),
            new(PortalClaims.Name, user.Name),
            new(PortalClaims.AuthTime, time.GetUtcNow().ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new(PortalClaims.AuthMethods, "mfa"),
            new(PortalClaims.AuthContexts, "c1"),
        };
        claims.AddRange(user.Roles.Select(r => new Claim(PortalClaims.Roles, r)));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName, PortalClaims.Name, PortalClaims.Roles));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
    }
}
