using System.Text.Json.Serialization;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;

namespace AutoDev.Contracts.Cases;

/// <summary>
/// The <c>RegisterMessage</c> Update argument (spec Sections 4.2 and D18): an inbox ref in a dispatcher-signed
/// envelope, never text. The phase that uses it runs <c>StoreRawMessage</c> -> <c>RedactAndScan</c> ->
/// <c>content-safety-screen</c> first. Update ID = <see cref="InboxId"/>.
/// </summary>
/// <param name="SenderOid">The sender's Entra object ID, as resolved by the dispatcher.</param>
public sealed record InboundMessage(
    string CaseId,
    string ThreadKey,
    InboxRef InboxRef,
    InboundMessageKind Kind,
    DateTimeOffset ReceivedAt,
    string? SenderOid = null,
    SignedEnvelope? Envelope = null) : ISignedMessage
{
    /// <summary>The inbox ID, used as the update ID.</summary>
    [JsonIgnore]
    public string InboxId => InboxRef.InboxId;

    /// <inheritdoc />
    public string EnvelopeKind() => WorkflowMessages.Case.RegisterMessage;

    /// <inheritdoc />
    public string EnvelopeAudience() => WorkflowIds.Case(CaseId);

    /// <inheritdoc />
    public KeyPurpose EnvelopePurpose() => KeyPurpose.SignalEnvelope;

    /// <inheritdoc />
    public IEnumerable<string?> CanonicalFields() =>
    [
        CaseId, ThreadKey, InboxRef.InboxId, InboxRef.Source, InboxRef.BlobRef, InboxRef.BodySha256,
        CanonicalEncoding.Timestamp(InboxRef.ReceivedAt), Kind.ToString(), CanonicalEncoding.Timestamp(ReceivedAt), SenderOid,
    ];
}
