using AutoDev.Contracts;
using AutoDev.Contracts.Coordination;
using Temporalio.Client;
using Temporalio.Exceptions;

namespace AutoDev.Activities.Integrations.Repo;

/// <summary>
/// <see cref="IRepoCoordinatorClient"/> over a Temporal client, using the type, queue and message names from Contracts
/// (<see cref="WorkflowTypes"/>, <see cref="TaskQueues"/>, <see cref="WorkflowMessages"/>).
/// </summary>
public sealed class TemporalRepoCoordinatorClient(ITemporalClient client) : IRepoCoordinatorClient
{
    /// <inheritdoc />
    public async Task AcquireAsync(LeaseRequest request, CancellationToken cancellationToken = default)
    {
        var acquire = new LeaseAcquire(request.CaseWorkflowId, request.LeaseId, request.Paths, request.RequestedAt);
        var options = new WorkflowOptions(request.CoordinatorId, TaskQueues.Orchestration)
        {
            Rpc = new RpcOptions { CancellationToken = cancellationToken },
        };
        options.SignalWithStart(WorkflowMessages.RepoCoordinator.Acquire, [acquire]);
        await client.StartWorkflowAsync(WorkflowTypes.RepoCoordinator, [RepoCoordinatorState.Empty(request.Repo)], options);
    }

    /// <inheritdoc />
    public async Task<bool> ReleaseAsync(LeaseRelease release, CancellationToken cancellationToken = default)
    {
        try
        {
            await client.GetWorkflowHandle(release.CoordinatorId).SignalAsync(WorkflowMessages.RepoCoordinator.Release, [release],
                new WorkflowSignalOptions { Rpc = new RpcOptions { CancellationToken = cancellationToken } });
            return true;
        }
        catch (RpcException e) when (e.Code == RpcException.StatusCode.NotFound)
        {
            return false;
        }
    }

    /// <inheritdoc />
    public async Task<RepoLeaseView?> GetLeasesAsync(string coordinatorId, CancellationToken cancellationToken = default)
    {
        try
        {
            return await client.GetWorkflowHandle(coordinatorId).QueryAsync<RepoLeaseView>(WorkflowMessages.RepoCoordinator.GetLeases, [],
                new WorkflowQueryOptions { Rpc = new RpcOptions { CancellationToken = cancellationToken } });
        }
        catch (RpcException e) when (e.Code == RpcException.StatusCode.NotFound)
        {
            return null;
        }
    }
}
