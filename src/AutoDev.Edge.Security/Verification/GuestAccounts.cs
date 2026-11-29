using System.Security.Claims;

namespace AutoDev.Edge.Security.Verification;

/// <summary>
/// Recognises Entra guest (B2B) accounts from ID token claims (spec Sections 8.5 and 9.1: guests are ineligible, and
/// review finding SEC-6: the portal rejects them at sign-in). A guest is any of:
/// <list type="bullet">
/// <item>the <c>acct</c> optional claim is <c>1</c> (guest);</item>
/// <item>a <c>userType</c> claim says <c>Guest</c>;</item>
/// <item>the <c>upn</c>, <c>unique_name</c> or <c>preferred_username</c> has the <c>#EXT#</c> guest UPN pattern.</item>
/// </list>
/// VERIFY(spec §8.5): the portal's Entra app registration emits the <c>acct</c> optional claim in ID tokens; without it the
/// UPN pattern is the remaining signal.
/// </summary>
public static class GuestAccounts
{
    /// <summary>The <c>acct</c> claim: 0 for a tenant member, 1 for a guest.</summary>
    public const string AccountTypeClaim = "acct";

    /// <summary>A <c>userType</c> claim (a claims-mapping policy may emit it).</summary>
    public const string UserTypeClaim = "userType";

    /// <summary>The marker Entra puts in a guest's UPN, for example <c>someone_contoso.com#EXT#@tenant.onmicrosoft.com</c>.</summary>
    public const string ExternalUpnMarker = "#EXT#";

    private static readonly string[] UpnClaims = ["upn", "unique_name", "preferred_username"];

    /// <summary>True when <paramref name="claims"/> describe a guest account.</summary>
    public static bool IsGuest(IEnumerable<Claim> claims)
    {
        foreach (Claim claim in claims)
        {
            if (claim.Type == AccountTypeClaim && claim.Value.Trim() == "1") return true;
            if (claim.Type == UserTypeClaim && string.Equals(claim.Value.Trim(), "Guest", StringComparison.OrdinalIgnoreCase)) return true;
            if (UpnClaims.Contains(claim.Type, StringComparer.Ordinal) && claim.Value.Contains(ExternalUpnMarker, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }
}
