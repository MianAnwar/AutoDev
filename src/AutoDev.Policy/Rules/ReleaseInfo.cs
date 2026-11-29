namespace AutoDev.Policy.Rules;

/// <summary><c>release.yaml</c>: the signed policy release version stamped on every decision (spec Section 8.10).</summary>
public sealed class ReleaseInfo
{
    public string Version { get; set; } = "";
}
