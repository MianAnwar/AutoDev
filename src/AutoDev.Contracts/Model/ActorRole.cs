using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>
/// Roles from spec Section 8.1. Group roles come from live Entra membership and travel in <c>VerifiedActor</c> tokens;
/// contextual roles (Requester, CaseOwner) are decided by comparing object IDs with the case.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ActorRole>))]
public enum ActorRole
{
    /// <summary>REQ.</summary>
    Requester,
    /// <summary>CO: the owning team's on-call engineer.</summary>
    CaseOwner,
    /// <summary>APP: CODEOWNER of the scoped paths and member of <c>grp-autodev-approvers-&lt;team&gt;</c>.</summary>
    PlanApprover,
    /// <summary>PO: required for features.</summary>
    ProductOwner,
    /// <summary>EM.</summary>
    EngineeringManager,
    /// <summary>TL: technical lead and CODEOWNER.</summary>
    TechLead,
    /// <summary>DIR: last rung of the High-tier ladder.</summary>
    Director,
    /// <summary>RM.</summary>
    ReleaseManager,
    /// <summary>REV: PR reviewer and merger.</summary>
    Reviewer,
    /// <summary>SEC.</summary>
    SecurityChampion,
    /// <summary>APO.</summary>
    AiPlatformOwner,
    /// <summary>OPS.</summary>
    PlatformOnCall,
    /// <summary>PRIV.</summary>
    PrivacyCompliance,
}
