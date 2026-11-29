using AutoDev.Activities.Integrations.Control;
using AutoDev.Activities.Integrations.GitHub;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Coordination;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using Microsoft.Extensions.Logging;

namespace AutoDev.Activities.Integrations.Repo;

/// <summary>
/// Repo leases and base drift (spec Sections 4.6, 10.2 and 10.4). A workflow cannot send an Update to another workflow, so
/// leases travel as signals; grants and losses are signed here with the lease-signal key so cases can verify them.
/// </summary>
public sealed class RepoActivities(
    IRepoCoordinatorClient coordinator,
    IGitHubReader github,
    IEnumerable<ITokenSigner> signers,
    TimeProvider time,
    ILogger<RepoActivities> logger) : IRepoActivities
{
    /// <inheritdoc />
    public async Task RequestRepoLeaseAsync(LeaseRequest request)
    {
        if (request.CoordinatorId != WorkflowIds.RepoCoordinator(request.Repo)) throw ActivityFailures.NonRetryable(ErrorTypes.BadRequest);
        await coordinator.AcquireAsync(request, ActivityFailures.Token);
        logger.LeaseRequested(request.LeaseId, request.CoordinatorId);
    }

    /// <inheritdoc />
    public Task ReleaseRepoLeaseAsync(LeaseRelease release) => coordinator.ReleaseAsync(release, ActivityFailures.Token);

    /// <inheritdoc />
    public async Task<DriftResult> CheckBaseDriftAsync(DriftCheckRequest request)
    {
        CancellationToken ct = ActivityFailures.Token;
        RepoPin pin = request.Pin;
        string head = await github.GetBranchHeadAsync(pin.Repo, pin.BaseBranch, ct);
        if (head == pin.BaseSha) return new DriftResult(false, head, []);

        IReadOnlyList<string> changed = await github.CompareFilesAsync(pin.Repo, pin.BaseSha, head, ct);
        IReadOnlyList<string> scoped = changed.Where(path => PathScope.Covers(request.ScopePaths, path)).Order(StringComparer.Ordinal).ToList();
        // Drift on scoped files withdraws the approval and re-plans from the new pin; drift elsewhere keeps the pin.
        return scoped.Count == 0
            ? new DriftResult(false, head, [])
            : new DriftResult(true, head, scoped, pin with { BaseSha = head, PinnedAt = time.GetUtcNow(), PinRef = null });
    }

    /// <inheritdoc />
    public async Task<LeaseValidity> CheckRepoLeaseAsync(LeaseValidityRequest request)
    {
        RepoLeaseView? view = await coordinator.GetLeasesAsync(request.CoordinatorId, ActivityFailures.Token);
        LeaseRecord? lease = view?.Leases.FirstOrDefault(l => l.LeaseId == request.LeaseId);
        if (lease is null) return new LeaseValidity(false, "unknown");
        if (!string.Equals(lease.LeaseToken, request.LeaseToken, StringComparison.Ordinal)) return new LeaseValidity(false, "token_mismatch");
        if (lease.ExpiresAt <= time.GetUtcNow()) return new LeaseValidity(false, "expired");
        return new LeaseValidity(true);
    }

    /// <inheritdoc />
    public async Task<RepoLease> SignLeaseGrantAsync(RepoLease grant)
    {
        SignedEnvelope envelope = await SignAsync(grant, grant.ExpiresAt);
        return grant with { Envelope = envelope };
    }

    /// <inheritdoc />
    public async Task<LeaseLost> SignLeaseLostAsync(LeaseLost lost)
    {
        SignedEnvelope envelope = await SignAsync(lost, time.GetUtcNow() + SignalEnvelopes.MaxLifetime);
        return lost with { Envelope = envelope };
    }

    // Pure signature with no side effect; the envelope lives until the lease expires, capped at the 72 h maximum.
    private async Task<SignedEnvelope> SignAsync(ISignedMessage message, DateTimeOffset until)
    {
        DateTimeOffset now = time.GetUtcNow();
        TimeSpan lifetime = until - now;
        if (lifetime > SignalEnvelopes.MaxLifetime) lifetime = SignalEnvelopes.MaxLifetime;
        if (lifetime <= TimeSpan.Zero) lifetime = TimeSpan.FromMinutes(5);
        ITokenSigner signer = LocalSigners.For(signers, KeyPurpose.LeaseSignal);
        return await SignalEnvelopes.SignAsync(message, signer, now, lifetime, Guid.NewGuid().ToString("N"), ActivityFailures.Token);
    }
}
