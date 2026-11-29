using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>Autonomy per repo and change class (spec Section 8.3).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AutonomyLevel>))]
public enum AutonomyLevel
{
    /// <summary>Observe: shadow run through diagnosis; case ends Observed.</summary>
    L0,
    /// <summary>Propose: plan only; humans implement (ProposalOnly).</summary>
    L1,
    /// <summary>Draft PR after G1.</summary>
    L2,
    /// <summary>Expedited one-click approval for pre-approved change classes.</summary>
    L3,
}
