using AutoDev.Contracts.Model;

namespace AutoDev.Policy.Rules;

/// <summary><c>autonomy.yaml</c>: autonomy per repo and change class (spec Section 8.3).</summary>
public sealed class AutonomyPolicy
{
    /// <summary>New repos observe (L0) for this many days after onboarding.</summary>
    public int NewRepoObserveDays { get; set; } = 14;

    /// <summary>Deny by default: repos without an entry get this level.</summary>
    public AutonomyLevel Default { get; set; } = AutonomyLevel.L1;

    public Dictionary<string, RepoAutonomy> Repos { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
