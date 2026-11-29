namespace AutoDev.Policy;

/// <summary>Options bound from <c>AutoDev:Policy</c>.</summary>
public sealed class PolicyOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "AutoDev:Policy";

    /// <summary>The mounted <c>autodev-policy</c> release directory.</summary>
    public string PolicyPath { get; set; } = "";

    /// <summary>Local mode only: a YAML file seeding the fake CODEOWNERS and role directory.</summary>
    public string? LocalDirectoryPath { get; set; }

    /// <summary>Trusted public keys by tenant, snapshotted into every gate.</summary>
    public Dictionary<string, List<Directory.TrustedKeyOptions>> TrustedKeys { get; set; } = new(StringComparer.Ordinal);
}
