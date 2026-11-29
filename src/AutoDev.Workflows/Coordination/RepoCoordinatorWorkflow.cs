using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Coordination;
using AutoDev.Contracts.Model;
using AutoDev.Workflows.Cases;
using Microsoft.Extensions.Logging;
using Temporalio.Exceptions;
using Temporalio.Workflows;

namespace AutoDev.Workflows.Coordination;

/// <summary>
/// The entity workflow per repo, <c>repo/{owner}/{name}</c> (spec Sections 4.2 and 10.2): write leases with lease tokens,
/// path-overlap checks, a FIFO wait queue and soft path claims for open PRs. Grants and losses reach cases as
/// <c>RepoLeaseGranted</c> and <c>LeaseLost</c> signals signed by the <c>SignLeaseGrant</c> and <c>SignLeaseLost</c>
/// activities. AutoUpgrade; continues as new every 500 grants with its leases, queue and claims.
/// </summary>
[Workflow(VersioningBehavior = Temporalio.Common.VersioningBehavior.AutoUpgrade)]
public sealed class RepoCoordinatorWorkflow
{
    private static readonly TimeSpan SignRetryAfter = TimeSpan.FromMinutes(1);
    private RepoCoordinatorState _state;
    private int _changes;

    /// <summary>Signals can arrive with the start (signal-with-start), so state is built here.</summary>
    [WorkflowInit]
    public RepoCoordinatorWorkflow(RepoCoordinatorState state) => _state = state;

    private string CoordinatorId => WorkflowIds.RepoCoordinator(_state.Repo);

    /// <summary>Runs until the history grows, then continues as new with the same leases, queue and claims.</summary>
    [WorkflowRun]
    public async Task RunAsync(RepoCoordinatorState state)
    {
        while (true)
        {
            await ExpireAsync();
            bool signingFailed = await GrantAsync();
            bool rollOver = _state.GrantsThisRun >= RepoCoordinatorState.ContinueAsNewAfterGrants || Workflow.ContinueAsNewSuggested;
            if (rollOver && Workflow.AllHandlersFinished)
            {
                RepoCoordinatorState next = _state with { GrantsThisRun = 0 };
                throw Workflow.CreateContinueAsNewException((RepoCoordinatorWorkflow wf) => wf.RunAsync(next));
            }
            int seen = _changes;
            TimeSpan? wait = signingFailed ? SignRetryAfter
                : LeaseBook.NextExpiry(_state) is { } expiry ? Max(expiry - Workflow.UtcNow, TimeSpan.FromSeconds(1)) : null;
            if (wait is { } timeout) await Workflow.WaitConditionAsync(() => _changes != seen, timeout);
            else await Workflow.WaitConditionAsync(() => _changes != seen);
        }
    }

    /// <summary>Queues a lease request (signal-with-start from <c>RequestRepoLease</c>).</summary>
    [WorkflowSignal(WorkflowMessages.RepoCoordinator.Acquire)]
    public Task AcquireAsync(LeaseAcquire acquire)
    {
        _state = LeaseBook.Enqueue(_state, acquire);
        _changes++;
        return Task.CompletedTask;
    }

    /// <summary>Releases a lease, keeping a soft claim when the case has an open PR.</summary>
    [WorkflowSignal(WorkflowMessages.RepoCoordinator.Release)]
    public Task ReleaseAsync(LeaseRelease release)
    {
        _state = LeaseBook.Release(_state, release, Workflow.UtcNow);
        _changes++;
        return Task.CompletedTask;
    }

    /// <summary>The holder's renewal coroutine, every 30 min.</summary>
    [WorkflowSignal(WorkflowMessages.RepoCoordinator.Renew)]
    public Task RenewAsync(string leaseId)
    {
        _state = LeaseBook.Renew(_state, leaseId, Workflow.UtcNow);
        _changes++;
        return Task.CompletedTask;
    }

    /// <summary>The case's PR closed: drop its soft claim and anything else it held.</summary>
    [WorkflowSignal(WorkflowMessages.RepoCoordinator.DropClaim)]
    public Task DropClaimAsync(string caseWorkflowId)
    {
        _state = LeaseBook.DropClaim(_state, caseWorkflowId);
        _changes++;
        return Task.CompletedTask;
    }

    /// <summary>Leases, queue and soft claims.</summary>
    [WorkflowQuery(WorkflowMessages.RepoCoordinator.GetLeases)]
    public RepoLeaseView GetLeases() => new(_state.Repo, _state.Leases, _state.Queue, _state.Claims);

    private async Task ExpireAsync()
    {
        foreach (LeaseRecord lease in LeaseBook.Expired(_state, Workflow.UtcNow))
        {
            _state = LeaseBook.Remove(_state, lease.LeaseId);
            LeaseLost lost = new(CoordinatorId, lease.LeaseId, lease.CaseWorkflowId, LeaseLostReason.Expired, Workflow.UtcNow);
            try
            {
                LeaseLost signed = await Workflow.ExecuteActivityAsync((IRepoActivities a) => a.SignLeaseLostAsync(lost), ActivityOptionsCatalog.Integrations);
                await SignalCaseAsync(lease.CaseWorkflowId, signed);
            }
            catch (ActivityFailureException e) when (!TemporalException.IsCanceledException(e))
            {
                // The lease is gone either way; the holder's own lease check before each push still fails closed.
                Workflow.Logger.LogWarning("Could not sign LeaseLost for {LeaseId}", lease.LeaseId);
            }
        }
    }

    /// <summary>Grants what the queue allows; returns true when signing failed and should be retried later.</summary>
    private async Task<bool> GrantAsync()
    {
        foreach (LeaseAcquire request in LeaseBook.Grantable(_state))
        {
            DateTimeOffset now = Workflow.UtcNow;
            RepoLease grant = new(CoordinatorId, request.LeaseId, Workflow.NewGuid().ToString("N"), request.CaseWorkflowId, request.Paths,
                now, now + RepoCoordinatorState.LeaseTtl);
            RepoLease signed;
            try
            {
                signed = await Workflow.ExecuteActivityAsync((IRepoActivities a) => a.SignLeaseGrantAsync(grant), ActivityOptionsCatalog.Integrations);
            }
            catch (ActivityFailureException e) when (!TemporalException.IsCanceledException(e))
            {
                return true;
            }
            _state = LeaseBook.Grant(_state, request, grant.LeaseToken, now);
            if (!await SignalCaseAsync(request.CaseWorkflowId, signed))
                _state = LeaseBook.Remove(_state, request.LeaseId);         // the holder has closed: free the lease
        }
        return false;
    }

    private static async Task<bool> SignalCaseAsync(string caseWorkflowId, RepoLease grant)
    {
        try
        {
            await Workflow.GetExternalWorkflowHandle<CaseWorkflow>(caseWorkflowId).SignalAsync(wf => wf.RepoLeaseGrantedAsync(grant));
            return true;
        }
        catch (Exception e) when (!TemporalException.IsCanceledException(e) && e is TemporalException)
        {
            return false;
        }
    }

    private static async Task SignalCaseAsync(string caseWorkflowId, LeaseLost lost)
    {
        try
        {
            await Workflow.GetExternalWorkflowHandle<CaseWorkflow>(caseWorkflowId).SignalAsync(wf => wf.LeaseLostAsync(lost));
        }
        catch (Exception e) when (!TemporalException.IsCanceledException(e) && e is TemporalException)
        {
            Workflow.Logger.LogInformation("Lease holder {WorkflowId} is gone", caseWorkflowId);
        }
    }

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
}
