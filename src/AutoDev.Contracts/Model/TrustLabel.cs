using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>Manifest <c>classification.trust</c> (spec Sections 5.1 and 6.1); decides how content is rendered to models.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TrustLabel>))]
public enum TrustLabel
{
    [JsonStringEnumMemberName("trusted-config")]
    TrustedConfig,
    [JsonStringEnumMemberName("human-verified")]
    HumanVerified,
    [JsonStringEnumMemberName("untrusted-derived")]
    UntrustedDerived,
}
