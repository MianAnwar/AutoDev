namespace AutoDev.Workflows.Hosting;

/// <summary>
/// Temporal connection settings of a worker host, bound from <c>AutoDev:Temporal</c> (spec Section 11.5). Secrets (the API
/// key and the payload keys) come from Key Vault in production and user-secrets or environment variables locally; never
/// from appsettings.
/// </summary>
public sealed class TemporalHostOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "AutoDev:Temporal";

    /// <summary><c>&lt;namespace&gt;.&lt;account&gt;.tmprl.cloud:7233</c>, or <c>localhost:7233</c> locally.</summary>
    public string Host { get; set; } = "";

    /// <summary>For example <c>autodev-ssi-core-prod</c>.</summary>
    public string Namespace { get; set; } = "";

    /// <summary>Temporal Cloud API key (secret). When set, TLS is on.</summary>
    public string? ApiKey { get; set; }

    /// <summary>The payload codec key that encrypts new payloads.</summary>
    public string? PayloadKeyId { get; set; }

    /// <summary>AES-256 payload keys by ID, base64 (secret). Every listed key can decrypt.</summary>
    public Dictionary<string, string> PayloadKeys { get; set; } = new(StringComparer.Ordinal);
}
