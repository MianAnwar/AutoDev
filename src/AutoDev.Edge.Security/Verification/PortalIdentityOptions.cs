namespace AutoDev.Edge.Security.Verification;

/// <summary>
/// Entra OIDC settings of the portal (<c>AutoDev:Portal:Oidc</c>, spec Sections 3.2 and 8.5), shared by the portal (sign-in)
/// and the approval signer (ID token verification, step-up).
/// </summary>
public sealed class PortalIdentityOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "AutoDev:Portal:Oidc";

    /// <summary>The issuer of Local mode development ID tokens; never accepted in Production.</summary>
    public const string LocalDevIssuer = "autodev-local-dev";

    /// <summary>The Entra authority, for example <c>https://login.microsoftonline.com/{tenantId}/v2.0</c>.</summary>
    public string? Authority { get; set; }

    /// <summary>The portal's client ID: the audience of its ID tokens.</summary>
    public string? ClientId { get; set; }

    /// <summary>
    /// The portal's client secret for the code flow (Key Vault in production).
    /// TODO(spec §3.1): replace with a managed-identity client assertion (federated credential) so no secret exists.
    /// </summary>
    public string? ClientSecret { get; set; }

    /// <summary>The Conditional Access authentication context required for step-up (MFA within 10 min, compliant device).</summary>
    public string StepUpAuthContext { get; set; } = "c1";

    /// <summary>How recent the step-up sign-in must be (spec Section 8.4: MFA within 10 min).</summary>
    public TimeSpan StepUpMaxAge { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>Local mode only: the base64 HMAC key of development ID tokens (user-secrets), shared by the portal and the signer.</summary>
    public string? LocalDevSigningKey { get; set; }
}
