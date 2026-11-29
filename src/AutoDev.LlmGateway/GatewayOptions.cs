using AutoDev.Contracts.Model;

namespace AutoDev.LlmGateway;

/// <summary>Options bound from <c>AutoDev:LlmGateway</c> (spec Sections 9.1 and 10.3).</summary>
public sealed class GatewayOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "AutoDev:LlmGateway";

    /// <summary>The Claude API origin.</summary>
    public Uri Upstream { get; set; } = new("https://api.anthropic.com");

    /// <summary>The workspace each lane uses: P0 and P1 <c>prod-interactive</c>, P2 <c>prod-agents</c>, P3 <c>staging</c>.</summary>
    public Dictionary<LlmLane, string> LaneWorkspaces { get; set; } = new()
    {
        [LlmLane.P0] = "prod-interactive", [LlmLane.P1] = "prod-interactive", [LlmLane.P2] = "prod-agents", [LlmLane.P3] = "staging",
    };

    /// <summary>Token-bucket calibration per workspace: input tokens per minute.</summary>
    public Dictionary<string, long> InputTokensPerMinute { get; set; } = new(StringComparer.Ordinal)
    {
        ["prod-interactive"] = 400_000, ["prod-agents"] = 1_400_000, ["staging"] = 50_000,
    };

    /// <summary>Key Vault holding one API key per workspace (<c>claude-api-key-{workspace}</c>). Required in Production.</summary>
    public Uri? KeyVaultUri { get; set; }

    /// <summary>Redis for the shared token buckets. Required in Production.</summary>
    public string? RedisConnectionString { get; set; }

    /// <summary>
    /// Local mode only: a developer API key from user-secrets or the environment, never from appsettings. Without it
    /// the gateway forwards no credential.
    /// </summary>
    public string? LocalApiKey { get; set; }

    /// <summary>K3 agent stop: the gateway denies every call (driven by an App Configuration flag through reloadable configuration).</summary>
    public bool DenyAll { get; set; }

    /// <summary>VERIFY(spec §9.1): Workload Identity Federation for the HIPAA-ready organization. Off until confirmed.</summary>
    public bool UseWorkloadIdentityFederation { get; set; }
}
