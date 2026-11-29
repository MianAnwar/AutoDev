using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;

namespace AutoDev.Edge.Security.Temporal;

/// <summary>
/// Every Temporal call the edge makes (dispatcher and portal), by name from <c>WorkflowTypes</c> and <c>WorkflowMessages</c>
/// so the edge never references the Workflows assembly. The seam tests replace.
/// </summary>
public interface IEdgeWorkflowClient
{
    /// <summary><c>RegisterMessage</c> as update-with-start on <c>CaseWorkflow</c>.</summary>
    Task<CaseAck> RegisterMessageAsync(CaseUpdateWithStart request, CancellationToken cancellationToken = default);

    /// <summary><c>SubmitDecision</c> on <c>HumanGateWorkflow</c>, update ID <c>{gateId}:{actorOid}:{nonce}</c>.</summary>
    Task<GateStatus> SubmitDecisionAsync(string gateWorkflowId, GateDecisionRequest request, string updateId, CancellationToken cancellationToken = default);

    /// <summary>A signed signal (<c>PrEvent</c>, <c>CiEvent</c>) to <c>case/{caseId}</c>.</summary>
    Task SignalCaseAsync(string caseId, string signalName, ISignedMessage message, CancellationToken cancellationToken = default);

    /// <summary>The <c>GetStatus</c> query.</summary>
    Task<CaseStatus> GetStatusAsync(string caseId, CancellationToken cancellationToken = default);

    /// <summary>The <c>GetGate</c> query.</summary>
    Task<GateView> GetGateAsync(string gateWorkflowId, CancellationToken cancellationToken = default);

    /// <summary>The <c>RerunPhase</c> Update.</summary>
    Task RerunPhaseAsync(string caseId, RerunPhaseRequest request, string updateId, CancellationToken cancellationToken = default);

    /// <summary>The <c>Resume</c> Update.</summary>
    Task ResumeAsync(string caseId, ResumeRequest request, string updateId, CancellationToken cancellationToken = default);

    /// <summary>A Temporal batch <c>Pause</c> signal to the running cases matching <paramref name="visibilityQuery"/>; returns the job ID.</summary>
    Task<string> PauseBatchAsync(PauseCommand command, string visibilityQuery, CancellationToken cancellationToken = default);
}
