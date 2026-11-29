using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>GitHub check-suite or workflow-run conclusion carried by <c>CiEvent</c> and <c>PrState</c>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CiConclusion>))]
public enum CiConclusion
{
    Pending,
    Success,
    Failure,
    Cancelled,
    TimedOut,
    ActionRequired,
    Neutral,
    Skipped,
    Stale,
}
