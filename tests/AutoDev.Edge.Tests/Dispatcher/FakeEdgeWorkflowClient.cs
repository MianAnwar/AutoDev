using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using AutoDev.Edge.Security.Temporal;

namespace AutoDev.Edge.Tests.Dispatcher;

/// <summary>
/// Records every Temporal call; <see cref="Fault"/> makes every call throw. <see cref="Gates"/> and <see cref="Statuses"/>
/// answer the <c>GetGate</c> and <c>GetStatus</c> queries; a missing entry throws as an unanswered query would.
/// </summary>
public sealed class FakeEdgeWorkflowClient : IEdgeWorkflowClient
{
    public List<CaseUpdateWithStart> Registered { get; } = [];
    public Dictionary<string, GateView> Gates { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, CaseStatus> Statuses { get; } = new(StringComparer.Ordinal);
    public List<(string GateId, GateDecisionRequest Request, string UpdateId)> Decisions { get; } = [];
    public List<(string CaseId, string Signal, ISignedMessage Message)> Signals { get; } = [];
    public Exception? Fault { get; set; }

    public Task<CaseAck> RegisterMessageAsync(CaseUpdateWithStart request, CancellationToken cancellationToken = default)
    {
        ThrowIfFaulted();
        Registered.Add(request);
        return Task.FromResult(new CaseAck(request.Start.CaseId, CaseStateName.Received));
    }

    public Task<GateStatus> SubmitDecisionAsync(string gateWorkflowId, GateDecisionRequest request, string updateId, CancellationToken cancellationToken = default)
    {
        ThrowIfFaulted();
        Decisions.Add((gateWorkflowId, request, updateId));
        return Task.FromResult(GateStatus.Approved);
    }

    public Task SignalCaseAsync(string caseId, string signalName, ISignedMessage message, CancellationToken cancellationToken = default)
    {
        ThrowIfFaulted();
        Signals.Add((caseId, signalName, message));
        return Task.CompletedTask;
    }

    public Task<CaseStatus> GetStatusAsync(string caseId, CancellationToken cancellationToken = default) =>
        Statuses.TryGetValue(caseId, out CaseStatus? status) ? Task.FromResult(status) : throw new InvalidOperationException("The case workflow did not answer");

    public Task<GateView> GetGateAsync(string gateWorkflowId, CancellationToken cancellationToken = default) =>
        Gates.TryGetValue(gateWorkflowId, out GateView? gate) ? Task.FromResult(gate) : throw new InvalidOperationException("The gate workflow did not answer");
    public Task RerunPhaseAsync(string caseId, RerunPhaseRequest request, string updateId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task ResumeAsync(string caseId, ResumeRequest request, string updateId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<string> PauseBatchAsync(PauseCommand command, string visibilityQuery, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    private void ThrowIfFaulted()
    {
        if (Fault is not null) throw Fault;
    }
}
