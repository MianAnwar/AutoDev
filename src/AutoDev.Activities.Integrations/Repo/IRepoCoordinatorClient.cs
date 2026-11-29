using AutoDev.Contracts.Coordination;

namespace AutoDev.Activities.Integrations.Repo;

/// <summary>Talks to <c>RepoCoordinatorWorkflow</c> by name (spec Sections 4.2 and 10.2); activities never reference the workflow class.</summary>
public interface IRepoCoordinatorClient
{
    /// <summary>Signal-with-start <c>Acquire</c> on <c>repo/{owner}/{name}</c>.</summary>
    Task AcquireAsync(LeaseRequest request, CancellationToken cancellationToken = default);

    /// <summary>Signals <c>Release</c>; false when the coordinator does not exist.</summary>
    Task<bool> ReleaseAsync(LeaseRelease release, CancellationToken cancellationToken = default);

    /// <summary>Queries <c>GetLeases</c>; null when the coordinator does not exist.</summary>
    Task<RepoLeaseView?> GetLeasesAsync(string coordinatorId, CancellationToken cancellationToken = default);
}
