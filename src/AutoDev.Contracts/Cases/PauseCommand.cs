using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;

namespace AutoDev.Contracts.Cases;

/// <summary>
/// The <c>Pause</c> signal (spec Sections 4.4 and 8.7), signed by the kill-switch tooling and sent as a Temporal batch
/// signal, so the envelope is bound to the scope rather than one workflow. Unsigned pauses are dropped and logged as
/// security events. Resume assertions are bound to <see cref="CommandId"/>.
/// </summary>
/// <param name="ReasonCode">A stable code (for example <c>phi_egressed</c>); never free text.</param>
public sealed record PauseCommand(
    string CommandId,
    PauseLevel Level,
    KillSwitchScope Scope,
    string ReasonCode,
    DateTimeOffset IssuedAt,
    SignedEnvelope? Envelope = null) : ISignedMessage
{
    /// <summary>Verifies the kill-switch signature at <paramref name="now"/> (spec Section 11.3 <c>cmd.VerifySignature</c>).</summary>
    public bool VerifySignature(TrustedKeys keys, DateTimeOffset now) => SignalEnvelopes.IsValid(this, keys, now);

    /// <inheritdoc />
    public string EnvelopeKind() => WorkflowMessages.Case.Pause;

    /// <inheritdoc />
    public string EnvelopeAudience() => Scope.Key();

    /// <inheritdoc />
    public KeyPurpose EnvelopePurpose() => KeyPurpose.KillSwitch;

    /// <inheritdoc />
    public IEnumerable<string?> CanonicalFields() =>
        [CommandId, Level.ToString(), Scope.Key(), ReasonCode, CanonicalEncoding.Timestamp(IssuedAt)];
}
