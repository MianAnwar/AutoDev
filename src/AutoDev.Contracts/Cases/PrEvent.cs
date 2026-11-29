using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;

namespace AutoDev.Contracts.Cases;

/// <summary>
/// A GitHub PR webhook as a dispatcher-signed hint (spec Sections 3.3 and 10.4). Before any transition the case
/// re-reads the PR with <c>FetchPrState</c> and ignores events whose head SHA is not current.
/// </summary>
/// <param name="DeliveryId"><c>X-GitHub-Delivery</c>.</param>
/// <param name="CommentId">For review and revise comments: re-read by ID before use.</param>
public sealed record PrEvent(
    string CaseId,
    string DeliveryId,
    PrEventKind Kind,
    RepoId Repo,
    int PrNumber,
    string HeadSha,
    DateTimeOffset ReceivedAt,
    long? CommentId = null,
    string? SenderLogin = null,
    SignedEnvelope? Envelope = null) : ISignedMessage
{
    /// <inheritdoc />
    public string EnvelopeKind() => WorkflowMessages.Case.PrEvent;

    /// <inheritdoc />
    public string EnvelopeAudience() => WorkflowIds.Case(CaseId);

    /// <inheritdoc />
    public KeyPurpose EnvelopePurpose() => KeyPurpose.SignalEnvelope;

    /// <inheritdoc />
    public IEnumerable<string?> CanonicalFields() =>
    [
        CaseId, DeliveryId, Kind.ToString(), Repo.FullName(), CanonicalEncoding.Number(PrNumber), HeadSha,
        CanonicalEncoding.Timestamp(ReceivedAt), CommentId is { } id ? CanonicalEncoding.Number(id) : null, SenderLogin,
    ];
}
