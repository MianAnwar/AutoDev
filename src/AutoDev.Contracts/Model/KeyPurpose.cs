using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>
/// What a trusted public key may verify. Separate purposes stop a compromised dispatcher key from minting approvals
/// (spec Sections 3.2 and 8.5).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<KeyPurpose>))]
public enum KeyPurpose
{
    /// <summary><c>VerifiedActor</c> tokens, minted only by <c>autodev-approval-signer</c> (HSM key).</summary>
    ActorToken,
    /// <summary>Dispatcher-signed envelopes: <c>RegisterMessage</c>, <c>PrEvent</c>, <c>CiEvent</c>.</summary>
    SignalEnvelope,
    /// <summary>Coordinator grants and losses, signed by an integrations activity.</summary>
    LeaseSignal,
    /// <summary>Signed <c>Pause</c> commands from the kill-switch tooling.</summary>
    KillSwitch,
}
