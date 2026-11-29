using System.Globalization;
using System.Security.Claims;
using AutoDev.Contracts.Model;
using AutoDev.Edge.Security.Verification;
using Microsoft.AspNetCore.Authentication;

namespace AutoDev.Portal.Security;

/// <summary>
/// The portal user's claims (Entra ID token claims, unmapped) and the ID token forwarded to the approval signer.
/// App roles carry <see cref="ActorRole"/> names.
/// VERIFY(spec §8.5): app role values in the Entra app registration match the <see cref="ActorRole"/> names.
/// </summary>
public static class PortalClaims
{
    public const string ObjectId = "oid";
    public const string Name = "name";
    public const string Roles = "roles";
    public const string AuthTime = "auth_time";
    public const string AuthMethods = "amr";
    public const string AuthContexts = "acrs";

    /// <summary>The operators policy: platform on-call, AI Platform Owner or Security (parking lot, kill switch).</summary>
    public const string OperatorsPolicy = "operators";

    /// <summary>The roles of the operators policy.</summary>
    public static readonly string[] OperatorRoles =
        [nameof(ActorRole.PlatformOnCall), nameof(ActorRole.AiPlatformOwner), nameof(ActorRole.SecurityChampion)];

    /// <summary>The signed-in user's object ID.</summary>
    public static string? Oid(ClaimsPrincipal user) => user.FindFirst(ObjectId)?.Value;

    /// <summary>True when the user holds <paramref name="role"/>.</summary>
    public static bool HasRole(ClaimsPrincipal user, ActorRole role) => user.HasClaim(Roles, role.ToString());

    /// <summary>The sign-in facts used for the step-up pre-check (the signer and the gate validator decide).</summary>
    public static PortalIdentity? Identity(ClaimsPrincipal user)
    {
        if (Oid(user) is not { } oid) return null;
        DateTimeOffset? authTime = long.TryParse(user.FindFirst(AuthTime)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out long seconds)
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : null;
        return new PortalIdentity(oid, null, authTime, user.FindAll(AuthMethods).Select(c => c.Value).ToList(),
            user.FindAll(AuthContexts).Select(c => c.Value).ToList());
    }

    /// <summary>
    /// The ID token to forward to the approval signer: the saved Entra ID token in Production; in Local mode a development
    /// token for the dev user, signed with the shared development key, so the signer runs its real verification code.
    /// </summary>
    public static async Task<string?> IdTokenAsync(HttpContext http, PortalIdentityOptions oidc, bool production, TimeProvider time)
    {
        if (production) return await http.GetTokenAsync("id_token");
        if (Identity(http.User) is not { } identity || oidc.LocalDevSigningKey is null || oidc.ClientId is null) return null;
        return LocalDevIdTokens.Create(Convert.FromBase64String(oidc.LocalDevSigningKey), oidc.ClientId, identity.Oid, time.GetUtcNow(),
            identity.AuthTime, identity.AuthMethods, identity.AuthContexts, TimeSpan.FromMinutes(10));
    }
}
