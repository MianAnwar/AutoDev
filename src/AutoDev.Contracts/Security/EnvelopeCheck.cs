using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Security;

/// <summary>Result of <see cref="SignalEnvelopes.Verify"/>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<EnvelopeCheck>))]
public enum EnvelopeCheck
{
    Valid,
    Missing,
    Malformed,
    UnknownKey,
    WrongPurpose,
    KeyNotValidAtTime,
    BadSignature,
    Expired,
    NotYetValid,
    LifetimeTooLong,
}
