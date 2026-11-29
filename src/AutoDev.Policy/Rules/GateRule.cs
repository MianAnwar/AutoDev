using AutoDev.Contracts.Model;

namespace AutoDev.Policy.Rules;

/// <summary>Who decides a non-plan gate, its expiry and reminders.</summary>
public sealed class GateRule
{
    public List<ActorRole> Roles { get; set; } = [];

    public double ExpiryBusinessDays { get; set; } = 5;

    public List<LadderRule> Ladder { get; set; } = [];
}
