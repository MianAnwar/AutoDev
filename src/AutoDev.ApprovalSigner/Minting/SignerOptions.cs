namespace AutoDev.ApprovalSigner.Minting;

/// <summary>Settings of <c>autodev-approval-signer</c> (<c>AutoDev:ApprovalSigner</c>, spec Sections 3.1 and 8.5).</summary>
public sealed class SignerOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "AutoDev:ApprovalSigner";

    /// <summary>The section of the actor-token signing key (<c>KeyId</c>, <c>KeyUri</c>).</summary>
    public const string KeySection = "AutoDev:ApprovalSigner:Key";

    /// <summary>The tenant whose ledger chain records mints and rejections.</summary>
    public string Tenant { get; set; } = "";

    /// <summary>
    /// Production: the Entra client IDs (<c>azp</c>/<c>appid</c>) of the ingress and portal workload identities, the only
    /// callers allowed.
    /// </summary>
    public List<string> AllowedCallerAppIds { get; set; } = [];

    /// <summary>Production: the Entra authority that issues caller tokens.</summary>
    public string? CallerAuthority { get; set; }

    /// <summary>Production: the signer's application ID URI (the caller token audience).</summary>
    public string? CallerAudience { get; set; }

    /// <summary>Base64 HMAC key for actor <c>idHash</c> values in logs (spec Section 7.1); Key Vault in production.</summary>
    public string? ActorHashKey { get; set; }

    /// <summary>Rejections per identity within <see cref="RejectionWindow"/> that raise the P2 alert (spec Section 8.5).</summary>
    public int RejectionAlertThreshold { get; set; } = 5;

    /// <summary>The rejection alert window.</summary>
    public TimeSpan RejectionWindow { get; set; } = TimeSpan.FromMinutes(10);
}
