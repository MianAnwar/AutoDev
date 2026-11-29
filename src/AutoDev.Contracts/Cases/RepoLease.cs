using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;

namespace AutoDev.Contracts.Cases;

/// <summary>
/// The <c>RepoLeaseGranted{leaseId, leaseToken}</c> signal from <c>RepoCoordinatorWorkflow</c>, signed by the
/// <c>SignLeaseGrant</c> activity (spec Sections 4.2 and 10.2). The lease token is a validity check before each push,
/// not a fence GitHub enforces.
/// </summary>
/// <param name="CoordinatorId"><c>repo/{owner}/{name}</c>.</param>
/// <param name="LeaseId"><c>{caseId}:{attempt}</c>.</param>
public sealed record RepoLease(
    string CoordinatorId,
    string LeaseId,
    string LeaseToken,
    string CaseWorkflowId,
    IReadOnlyList<string> Paths,
    DateTimeOffset GrantedAt,
    DateTimeOffset ExpiresAt,
    SignedEnvelope? Envelope = null) : ISignedMessage
{
    /// <inheritdoc />
    public string EnvelopeKind() => WorkflowMessages.Case.RepoLeaseGranted;

    /// <inheritdoc />
    public string EnvelopeAudience() => CaseWorkflowId;

    /// <inheritdoc />
    public KeyPurpose EnvelopePurpose() => KeyPurpose.LeaseSignal;

    /// <inheritdoc />
    public IEnumerable<string?> CanonicalFields() =>
    [
        CoordinatorId, LeaseId, LeaseToken, CaseWorkflowId, CanonicalEncoding.List(Paths),
        CanonicalEncoding.Timestamp(GrantedAt), CanonicalEncoding.Timestamp(ExpiresAt),
    ];
}
