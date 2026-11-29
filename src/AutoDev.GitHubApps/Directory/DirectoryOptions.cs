namespace AutoDev.GitHubApps.Directory;

/// <summary>Options bound from <c>AutoDev:Directory</c>: the configured principal map (spec Section 8.5).</summary>
public sealed class DirectoryOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "AutoDev:Directory";

    /// <summary>Principals keyed by Entra object ID.</summary>
    public Dictionary<string, PrincipalRecord> Principals { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
