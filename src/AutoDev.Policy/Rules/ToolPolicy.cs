namespace AutoDev.Policy.Rules;

/// <summary><c>tool-policy.yaml</c>: allowed tools per agent, protected paths and path classes (spec Sections 5.3, 5.4 and 9.1).</summary>
public sealed class ToolPolicy
{
    /// <summary>The default protected set (Restricted tier), plus each repo's <c>ciExecutedPaths</c>.</summary>
    public List<string> ProtectedPaths { get; set; } = [];

    /// <summary>PHI-fixture deny-list: agents may not read or write these.</summary>
    public List<string> PhiFixtureDenyList { get; set; } = [];

    /// <summary>MSBuild elements a <c>.csproj</c> edit may not add.</summary>
    public List<string> CsprojDeniedElements { get; set; } = [];

    /// <summary>Keyed by agent name (<c>investigator</c>, <c>impact-analyst</c>, <c>reproducer</c>, <c>implementer</c>).</summary>
    public Dictionary<string, AgentTools> Agents { get; set; } = new(StringComparer.Ordinal);

    public PathClasses PathClasses { get; set; } = new();
}
