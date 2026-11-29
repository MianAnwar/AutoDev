using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>Why <c>RepoCoordinatorWorkflow</c> sent <c>LeaseLost</c> (spec Section 10.2).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<LeaseLostReason>))]
public enum LeaseLostReason
{
    /// <summary>The 6 h TTL passed without a renewal.</summary>
    Expired,
    /// <summary>An operator or kill switch revoked it.</summary>
    Revoked,
}
