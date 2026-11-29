using AutoDev.Contracts.Model;

namespace AutoDev.Policy.Rules;

/// <summary>The autonomy of one repo, with per-class overrides (L3 only for pre-approved classes).</summary>
public sealed class RepoAutonomy
{
    public AutonomyLevel Default { get; set; } = AutonomyLevel.L1;

    public Dictionary<ChangeClass, AutonomyLevel> Classes { get; set; } = [];
}
