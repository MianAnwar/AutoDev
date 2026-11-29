namespace AutoDev.Data;

/// <summary>Options bound from <c>AutoDev:Artifacts</c>.</summary>
public sealed class ArtifactStoreOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "AutoDev:Artifacts";

    /// <summary><c>InMemory</c>, <c>FileSystem</c> or <c>AzureBlob</c>. Defaults by mode: Local is InMemory, Production is AzureBlob.</summary>
    public string? Store { get; set; }

    /// <summary>The <c>{env}</c> path segment: dev, staging or prod.</summary>
    public string Environment { get; set; } = "dev";

    /// <summary>Root folder of the FileSystem store.</summary>
    public string? LocalRoot { get; set; }

    /// <summary>Blob service URI per tenant (the logical root <c>autodev-artifacts-{tenant}</c>); credentials come from Azure.Identity.</summary>
    public Dictionary<string, Uri> Accounts { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Blob service URI holding the <c>ledger-anchors</c> container.</summary>
    public Uri? LedgerAnchorAccount { get; set; }

    /// <summary>The CMK label recorded in manifests per container, for example <c>clean</c> = <c>kv-autodev-clean-cmk/7</c>.</summary>
    public Dictionary<string, string> EncryptionKeyIds { get; set; } = new(StringComparer.Ordinal);

    /// <summary>WORM policy mode for approvals, policy decisions and anchors: Locked in production (Section 6.4).</summary>
    public bool LockWormPolicies { get; set; } = true;
}
