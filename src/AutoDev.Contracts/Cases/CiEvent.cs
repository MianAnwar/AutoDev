using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;

namespace AutoDev.Contracts.Cases;

/// <summary>A GitHub CI webhook as a dispatcher-signed hint (spec Sections 2.3 row 30 and 10.4).</summary>
/// <param name="RunId">The workflow run ID; the CI re-run marker uses it.</param>
public sealed record CiEvent(
    string CaseId,
    string DeliveryId,
    RepoId Repo,
    int PrNumber,
    string HeadSha,
    long RunId,
    string WorkflowName,
    CiConclusion Conclusion,
    DateTimeOffset ReceivedAt,
    SignedEnvelope? Envelope = null) : ISignedMessage
{
    /// <inheritdoc />
    public string EnvelopeKind() => WorkflowMessages.Case.CiEvent;

    /// <inheritdoc />
    public string EnvelopeAudience() => WorkflowIds.Case(CaseId);

    /// <inheritdoc />
    public KeyPurpose EnvelopePurpose() => KeyPurpose.SignalEnvelope;

    /// <inheritdoc />
    public IEnumerable<string?> CanonicalFields() =>
    [
        CaseId, DeliveryId, Repo.FullName(), CanonicalEncoding.Number(PrNumber), HeadSha, CanonicalEncoding.Number(RunId),
        WorkflowName, Conclusion.ToString(), CanonicalEncoding.Timestamp(ReceivedAt),
    ];
}
