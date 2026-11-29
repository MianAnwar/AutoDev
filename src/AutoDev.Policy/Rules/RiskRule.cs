using AutoDev.Contracts.Model;

namespace AutoDev.Policy.Rules;

/// <summary>One risk-map rule. Tags: <c>consequential</c>, <c>phi</c>, <c>pii</c>, <c>dal-write</c>, <c>auth</c>.</summary>
public sealed class RiskRule
{
    public List<string> Paths { get; set; } = [];

    public RiskTier Tier { get; set; }

    public List<string> Tags { get; set; } = [];
}
