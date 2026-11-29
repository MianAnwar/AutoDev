using AutoDev.Contracts.Coordination;

namespace AutoDev.Workflows.Coordination;

/// <summary>
/// The pure lease rules of <c>RepoCoordinatorWorkflow</c> (spec Section 10.2): at most 3 concurrent write leases per
/// repo, never two with overlapping path sets, FIFO queueing, a 6 h TTL extended by renewals, and soft path claims kept
/// after a PR opens until it closes.
/// </summary>
public static class LeaseBook
{
    /// <summary>Queues an <c>Acquire</c>; a repeated one (same lease ID) is ignored.</summary>
    public static RepoCoordinatorState Enqueue(RepoCoordinatorState state, LeaseAcquire acquire) =>
        state.Leases.Any(l => l.LeaseId == acquire.LeaseId) || state.Queue.Any(q => q.LeaseId == acquire.LeaseId)
            ? state
            : state with { Queue = [.. state.Queue, acquire] };

    /// <summary>
    /// Releases a lease or drops a queued request; an open PR keeps a soft claim on the lease's paths. Releasing an
    /// unknown or released lease is a no-op.
    /// </summary>
    public static RepoCoordinatorState Release(RepoCoordinatorState state, LeaseRelease release, DateTimeOffset now)
    {
        LeaseRecord? lease = state.Leases.FirstOrDefault(l => l.LeaseId == release.LeaseId);
        RepoCoordinatorState next = state with
        {
            Leases = [.. state.Leases.Where(l => l.LeaseId != release.LeaseId)],
            Queue = [.. state.Queue.Where(q => q.LeaseId != release.LeaseId)],
        };
        if (lease is null || !release.KeepSoftClaim) return next;
        SoftClaim claim = new(lease.CaseWorkflowId, lease.Paths, null, now);
        return next with { Claims = [.. next.Claims.Where(c => c.CaseWorkflowId != lease.CaseWorkflowId), claim] };
    }

    /// <summary>Extends a held lease by the TTL; an unknown lease is ignored.</summary>
    public static RepoCoordinatorState Renew(RepoCoordinatorState state, string leaseId, DateTimeOffset now) => state with
    {
        Leases = [.. state.Leases.Select(l => l.LeaseId == leaseId ? l with { ExpiresAt = now + RepoCoordinatorState.LeaseTtl } : l)],
    };

    /// <summary>The case's PR closed (or the case ended): its soft claims, leases and queued requests are freed.</summary>
    public static RepoCoordinatorState DropClaim(RepoCoordinatorState state, string caseWorkflowId) => state with
    {
        Claims = [.. state.Claims.Where(c => c.CaseWorkflowId != caseWorkflowId)],
        Leases = [.. state.Leases.Where(l => l.CaseWorkflowId != caseWorkflowId)],
        Queue = [.. state.Queue.Where(q => q.CaseWorkflowId != caseWorkflowId)],
    };

    /// <summary>
    /// The queued requests that can be granted now, in FIFO order: a request is granted only when a slot is free and its
    /// paths overlap neither a held lease nor an earlier request still waiting, so a blocked request is not starved.
    /// </summary>
    public static IReadOnlyList<LeaseAcquire> Grantable(RepoCoordinatorState state)
    {
        var granted = new List<LeaseAcquire>();
        var blocked = new List<LeaseAcquire>();
        int held = state.Leases.Count;
        foreach (LeaseAcquire request in state.Queue)
        {
            bool free = held + granted.Count < RepoCoordinatorState.MaxConcurrentLeases
                && !state.Leases.Any(l => PathSets.Overlap(l.Paths, request.Paths))
                && !granted.Any(g => PathSets.Overlap(g.Paths, request.Paths))
                && !blocked.Any(b => PathSets.Overlap(b.Paths, request.Paths));
            if (free) granted.Add(request);
            else blocked.Add(request);
        }
        return granted;
    }

    /// <summary>Records a grant with its lease token.</summary>
    public static RepoCoordinatorState Grant(RepoCoordinatorState state, LeaseAcquire request, string leaseToken, DateTimeOffset now) => state with
    {
        Leases = [.. state.Leases, new LeaseRecord(request.LeaseId, request.CaseWorkflowId, request.Paths, leaseToken, now, now + RepoCoordinatorState.LeaseTtl)],
        Queue = [.. state.Queue.Where(q => q.LeaseId != request.LeaseId)],
        GrantsThisRun = state.GrantsThisRun + 1,
    };

    /// <summary>Removes a lease (expired, or its holder could not be signalled).</summary>
    public static RepoCoordinatorState Remove(RepoCoordinatorState state, string leaseId) =>
        state with { Leases = [.. state.Leases.Where(l => l.LeaseId != leaseId)] };

    /// <summary>Leases whose TTL has passed without a renewal.</summary>
    public static IReadOnlyList<LeaseRecord> Expired(RepoCoordinatorState state, DateTimeOffset now) =>
        [.. state.Leases.Where(l => l.ExpiresAt <= now)];

    /// <summary>The next lease expiry, if any lease is held.</summary>
    public static DateTimeOffset? NextExpiry(RepoCoordinatorState state) =>
        state.Leases.Count == 0 ? null : state.Leases.Min(l => l.ExpiresAt);
}
