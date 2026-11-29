using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Coordination;
using AutoDev.Contracts.Catalog;
using Temporalio.Activities;

namespace AutoDev.Contracts.Activities;

/// <summary>
/// Repo leases and base drift (spec Sections 4.6 and 10.2). A workflow cannot send an Update to another workflow, so
/// leases are signals: these activities signal-with-start the coordinator and sign its grants and losses.
/// </summary>
[ActivityInterface(TaskQueues.Integrations, ImplementingGroups.Integrations)]
public interface IRepoActivities
{
    /// <summary>Signal-with-start <c>RepoCoordinatorWorkflow</c> (<c>repo/{owner}/{name}</c>) with <c>Acquire</c>.</summary>
    [Activity(ActivityNames.RequestRepoLease)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.LeaseRequest), "lease ID {caseId}:{attempt}; the coordinator ignores a repeated Acquire")]
    Task RequestRepoLeaseAsync(LeaseRequest request);

    /// <summary>Signals <c>Release{leaseId, keepSoftClaim}</c>.</summary>
    [Activity(ActivityNames.ReleaseRepoLease)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Integrations), "releasing an unknown or released lease is a no-op")]
    Task ReleaseRepoLeaseAsync(LeaseRelease release);

    /// <summary>Compares the base branch head with the pin on the scoped files.</summary>
    [Activity(ActivityNames.CheckBaseDrift)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Integrations), "read-only")]
    Task<DriftResult> CheckBaseDriftAsync(DriftCheckRequest request);

    /// <summary>The lease validity check before a push (queries <c>GetLeases</c>).</summary>
    [Activity(ActivityNames.CheckRepoLease)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Integrations), "read-only")]
    Task<LeaseValidity> CheckRepoLeaseAsync(LeaseValidityRequest request);

    /// <summary>Signs a <c>RepoLeaseGranted</c> signal for the coordinator (lease-signal key).</summary>
    [Activity(ActivityNames.SignLeaseGrant)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Integrations), "pure signature; no side effect")]
    Task<RepoLease> SignLeaseGrantAsync(RepoLease grant);

    /// <summary>Signs a <c>LeaseLost</c> signal for the coordinator (lease-signal key).</summary>
    [Activity(ActivityNames.SignLeaseLost)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Integrations), "pure signature; no side effect")]
    Task<LeaseLost> SignLeaseLostAsync(LeaseLost lost);
}
