using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>
/// Risk tiers of the approval matrix (spec Section 8.4). The feature variants (Medium feature, High feature) are the
/// same tier with <see cref="CaseKind.Feature"/>; the policy evaluator returns their quorum and role slots.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<RiskTier>))]
public enum RiskTier
{
    Low,
    Medium,
    High,
    /// <summary>No AutoDev implementation: ProposalOnly.</summary>
    Restricted,
}
