using AutoDev.Contracts.Security;

namespace AutoDev.Activities.Integrations.Control;

/// <summary>
/// Options bound from <c>AutoDev:Control</c> (spec Sections 4.6 and 8.7). In production these keys are fed by Azure App
/// Configuration (30 s refresh) through the configuration system; public keys only, never private material.
/// </summary>
public sealed class ControlOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "AutoDev:Control";

    /// <summary>The active <c>autodev-policy</c> release.</summary>
    public string PolicyVersion { get; set; } = "";

    /// <summary>The <c>autodev-config</c> snapshot in force, as an artifact ref.</summary>
    public string ConfigSnapshotId { get; set; } = "";

    /// <summary>The SHA-256 of the config snapshot.</summary>
    public string ConfigSnapshotSha256 { get; set; } = "";

    /// <summary>The LLM breaker flag published by the gateway (Section 10.7).</summary>
    public bool LlmBreakerOpen { get; set; }

    /// <summary>Production: the Key Vault P-256 key that signs lease grants and losses (purpose LeaseSignal).</summary>
    public Uri? LeaseSigningKeyId { get; set; }

    /// <summary>The key ID published in <see cref="TrustedKeys"/> for the lease-signal key.</summary>
    public string LeaseKeyId { get; set; } = "lease-signal";

    /// <summary>The public keys of the approval signer, dispatcher, lease signer and kill-switch tooling (Section 4.6).</summary>
    public List<TrustedKey> TrustedKeys { get; set; } = [];
}
