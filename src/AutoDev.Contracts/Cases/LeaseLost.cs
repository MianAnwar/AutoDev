using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;

namespace AutoDev.Contracts.Cases;

/// <summary>
/// The <c>LeaseLost{leaseId}</c> signal (spec Section 10.2), signed by the <c>SignLeaseLost</c> activity. The case
/// cancels the running child at a safe point, re-acquires and re-runs the phase from its inputs.
/// </summary>
public sealed record LeaseLost(
    string CoordinatorId,
    string LeaseId,
    string CaseWorkflowId,
    LeaseLostReason Reason,
    DateTimeOffset At,
    SignedEnvelope? Envelope = null) : ISignedMessage
{
    /// <inheritdoc />
    public string EnvelopeKind() => WorkflowMessages.Case.LeaseLost;

    /// <inheritdoc />
    public string EnvelopeAudience() => CaseWorkflowId;

    /// <inheritdoc />
    public KeyPurpose EnvelopePurpose() => KeyPurpose.LeaseSignal;

    /// <inheritdoc />
    public IEnumerable<string?> CanonicalFields() =>
        [CoordinatorId, LeaseId, CaseWorkflowId, Reason.ToString(), CanonicalEncoding.Timestamp(At)];
}
