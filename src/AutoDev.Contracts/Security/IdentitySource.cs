using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Security;

/// <summary>Where the approval signer verified the clicker (spec Section 8.5).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<IdentitySource>))]
public enum IdentitySource
{
    Slack,
    Teams,
    Portal,
    GitHub,
    /// <summary>Operator tooling (kill-switch resume, re-runs) through the portal's step-up sign-in.</summary>
    Operator,
}
