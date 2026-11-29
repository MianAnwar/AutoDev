using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Security;

/// <summary>A message that travels with a <see cref="SignedEnvelope"/> (signals, <c>RegisterMessage</c>, <c>Pause</c>).</summary>
public interface ISignedMessage
{
    /// <summary>The envelope, or null when unsigned (unsigned state-changing messages are dropped as security events).</summary>
    SignedEnvelope? Envelope { get; }

    /// <summary>The message kind, for example <c>PrEvent</c>; part of the signing input.</summary>
    string EnvelopeKind();

    /// <summary>Who the message is for: a workflow ID, or a kill-switch scope for batch signals.</summary>
    string EnvelopeAudience();

    /// <summary>The key purpose that may sign this kind.</summary>
    KeyPurpose EnvelopePurpose();

    /// <summary>The signed fields, in a fixed order. The envelope itself is not part of them.</summary>
    IEnumerable<string?> CanonicalFields();
}
