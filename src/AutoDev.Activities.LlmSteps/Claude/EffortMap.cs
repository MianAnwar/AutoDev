using SdkEffort = Anthropic.Models.Messages.Effort;
using ContractEffort = AutoDev.Contracts.Model.Effort;

namespace AutoDev.Activities.LlmSteps.Claude;

/// <summary>
/// Maps contract effort to the SDK enum (spec Sections 4.5 and 5.1). Anthropic 13.12.0 exposes <c>Effort.Xhigh</c>,
/// which resolves the spec's xhigh verify item for the C# SDK; the Section 9.3 contract test still decides whether
/// the HIPAA-ready organization accepts it (fallback: High).
/// </summary>
public static class EffortMap
{
    /// <summary>The SDK effort for <paramref name="effort"/>.</summary>
    public static SdkEffort ToSdk(ContractEffort effort) => effort switch
    {
        ContractEffort.Low => SdkEffort.Low,
        ContractEffort.Medium => SdkEffort.Medium,
        ContractEffort.High => SdkEffort.High,
        ContractEffort.XHigh => SdkEffort.Xhigh,
        _ => throw new ArgumentOutOfRangeException(nameof(effort)),
    };
}
