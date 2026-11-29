namespace AutoDev.Portal;

/// <summary>Settings of <c>autodev-portal</c> (<c>AutoDev:Portal</c>, spec Sections 3.1 and 3.2).</summary>
public sealed class PortalOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "AutoDev:Portal";

    /// <summary>The section of the kill-switch command signing key (<c>KeyId</c>, <c>KeyUri</c>).</summary>
    public const string KillSwitchKeySection = "AutoDev:Portal:KillSwitchKey";

    /// <summary>The tenant this portal serves.</summary>
    public string Tenant { get; set; } = "";

    /// <summary>Base64 HMAC key for actor <c>idHash</c> values (kill-switch records, logs; spec Section 7.1). Key Vault in production.</summary>
    public string? ActorHashKey { get; set; }

    /// <summary>Local mode only: the identity the labeled development sign-in uses.</summary>
    public DevUserOptions DevUser { get; set; } = new();
}

/// <summary>The Local mode development user. Never used in Production.</summary>
public sealed class DevUserOptions
{
    public string Oid { get; set; } = "00000000-0000-0000-0000-00000000d001";
    public string Name { get; set; } = "Local developer";

    /// <summary>Role names (<c>ActorRole</c> values), for example <c>PlanApprover</c>, <c>PlatformOnCall</c>.</summary>
    public List<string> Roles { get; set; } = [];
}
