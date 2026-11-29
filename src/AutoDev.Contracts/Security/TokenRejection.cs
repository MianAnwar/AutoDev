using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Security;

/// <summary>Why a token or envelope failed verification. Used as the <c>reason</c> label of validator rejections.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TokenRejection>))]
public enum TokenRejection
{
    None,
    Missing,
    Malformed,
    UnsupportedAlgorithm,
    WrongType,
    UnknownKey,
    WrongPurpose,
    KeyNotValidAtTime,
    BadSignature,
    Expired,
    NotYetValid,
    LifetimeTooLong,
    WrongAction,
    WrongSubject,
    WrongNonce,
    /// <summary>A <c>gate.decide</c> token whose <c>dec</c> claim is missing or differs from the submitted decision.</summary>
    WrongDecision,
    /// <summary>
    /// A <c>gate.decide</c> token whose <c>opt</c> claim differs from the submitted option, or is missing where the decision
    /// needs one (an Approve on a PlanApproval gate; see <see cref="VerifiedActorToken.RequiresOption"/>).
    /// </summary>
    WrongOption,
}
