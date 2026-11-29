using AutoDev.Contracts;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using Temporalio.Api.Batch.V1;
using Temporalio.Api.Common.V1;
using Temporalio.Api.WorkflowService.V1;
using Temporalio.Client;
using Temporalio.Common;
using Temporalio.Converters;

namespace AutoDev.Edge.Security.Temporal;

/// <summary>
/// <see cref="IEdgeWorkflowClient"/> over <see cref="ITemporalClient"/>, with name-based calls and the AutoDev data
/// converter (configured on the client).
/// </summary>
public sealed class TemporalEdgeWorkflowClient(ITemporalClient client) : IEdgeWorkflowClient
{
    /// <summary>The Temporal options for <paramref name="request"/>: start operation and update ID.</summary>
    public static WorkflowUpdateWithStartOptions ToOptions(CaseUpdateWithStart request)
    {
        var start = WithStartWorkflowOperation.Create(request.WorkflowType, [request.Start], new WorkflowOptions(request.WorkflowId, request.TaskQueue)
        {
            IdReusePolicy = request.IdReusePolicy,
            IdConflictPolicy = request.IdConflictPolicy,
            TypedSearchAttributes = new SearchAttributeCollection.Builder()
                .Set(AutoDevSearchAttributes.CaseId, request.Start.CaseId)
                .Set(AutoDevSearchAttributes.Tenant, request.Start.Tenant)
                .ToSearchAttributeCollection(),
        });
        return new WorkflowUpdateWithStartOptions(request.UpdateId, start);
    }

    /// <inheritdoc />
    public Task<CaseAck> RegisterMessageAsync(CaseUpdateWithStart request, CancellationToken cancellationToken = default)
    {
        WorkflowUpdateWithStartOptions options = ToOptions(request);
        options.Rpc = new RpcOptions { CancellationToken = cancellationToken };
        return client.ExecuteUpdateWithStartWorkflowAsync<CaseAck>(request.UpdateName, [request.Message], options);
    }

    /// <inheritdoc />
    public Task<GateStatus> SubmitDecisionAsync(string gateWorkflowId, GateDecisionRequest request, string updateId, CancellationToken cancellationToken = default) =>
        client.GetWorkflowHandle(gateWorkflowId).ExecuteUpdateAsync<GateStatus>(WorkflowMessages.Gate.SubmitDecision, [request],
            new WorkflowUpdateOptions(updateId) { Rpc = new RpcOptions { CancellationToken = cancellationToken } });

    /// <inheritdoc />
    public Task SignalCaseAsync(string caseId, string signalName, ISignedMessage message, CancellationToken cancellationToken = default) =>
        client.GetWorkflowHandle(WorkflowIds.Case(caseId)).SignalAsync(signalName, [message],
            new WorkflowSignalOptions { Rpc = new RpcOptions { CancellationToken = cancellationToken } });

    /// <inheritdoc />
    public Task<CaseStatus> GetStatusAsync(string caseId, CancellationToken cancellationToken = default) =>
        client.GetWorkflowHandle(WorkflowIds.Case(caseId)).QueryAsync<CaseStatus>(WorkflowMessages.Case.GetStatus, [],
            new WorkflowQueryOptions { Rpc = new RpcOptions { CancellationToken = cancellationToken } });

    /// <inheritdoc />
    public Task<GateView> GetGateAsync(string gateWorkflowId, CancellationToken cancellationToken = default) =>
        client.GetWorkflowHandle(gateWorkflowId).QueryAsync<GateView>(WorkflowMessages.Gate.GetGate, [],
            new WorkflowQueryOptions { Rpc = new RpcOptions { CancellationToken = cancellationToken } });

    /// <inheritdoc />
    public Task RerunPhaseAsync(string caseId, RerunPhaseRequest request, string updateId, CancellationToken cancellationToken = default) =>
        client.GetWorkflowHandle(WorkflowIds.Case(caseId)).ExecuteUpdateAsync(WorkflowMessages.Case.RerunPhase, [request],
            new WorkflowUpdateOptions(updateId) { Rpc = new RpcOptions { CancellationToken = cancellationToken } });

    /// <inheritdoc />
    public Task ResumeAsync(string caseId, ResumeRequest request, string updateId, CancellationToken cancellationToken = default) =>
        client.GetWorkflowHandle(WorkflowIds.Case(caseId)).ExecuteUpdateAsync(WorkflowMessages.Case.Resume, [request],
            new WorkflowUpdateOptions(updateId) { Rpc = new RpcOptions { CancellationToken = cancellationToken } });

    /// <inheritdoc />
    public async Task<string> PauseBatchAsync(PauseCommand command, string visibilityQuery, CancellationToken cancellationToken = default)
    {
        // VERIFY(spec §8.7): batch signal input encoding through the client's data converter (codec applied) on Temporal Cloud.
        var input = new Payloads();
        input.Payloads_.AddRange(await client.Options.DataConverter.ToPayloadsAsync([command]).ConfigureAwait(false));
        string jobId = $"pause-{command.CommandId}";
        await client.WorkflowService.StartBatchOperationAsync(new StartBatchOperationRequest
        {
            Namespace = client.Options.Namespace,
            JobId = jobId,
            Reason = command.ReasonCode,
            VisibilityQuery = visibilityQuery,
            SignalOperation = new BatchOperationSignal { Signal = WorkflowMessages.Case.Pause, Input = input, Identity = "autodev-portal" },
        }, new RpcOptions { CancellationToken = cancellationToken }).ConfigureAwait(false);
        return jobId;
    }
}
