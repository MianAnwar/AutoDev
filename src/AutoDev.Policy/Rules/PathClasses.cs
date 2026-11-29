namespace AutoDev.Policy.Rules;

/// <summary>Path classes used for change classes, test-weakening checks and generated or lock files.</summary>
public sealed class PathClasses
{
    public List<string> Tests { get; set; } = [];

    public List<string> Docs { get; set; } = [];

    public List<string> Generated { get; set; } = [];

    public List<string> LockFiles { get; set; } = [];

    public List<string> Migrations { get; set; } = [];

    /// <summary>Public contracts (OpenAPI documents, error-code catalogs).</summary>
    public List<string> PublicContracts { get; set; } = [];
}
