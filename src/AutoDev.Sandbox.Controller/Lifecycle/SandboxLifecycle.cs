using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Model;
using AutoDev.Data.Artifacts;
using AutoDev.Observability;
using AutoDev.Policy;
using AutoDev.Sandbox.Controller.Activities;
using AutoDev.Sandbox.Controller.Client;
using AutoDev.Sandbox.Controller.Logging;
using AutoDev.Sandbox.Controller.Provisioning;
using AutoDev.Sandbox.Controller.Repos;
using AutoDev.Sandbox.Protocol;
using Google.Protobuf;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Temporalio.Exceptions;

namespace AutoDev.Sandbox.Controller.Lifecycle;

/// <summary>
/// Acquire and release of single-use sandboxes (spec Sections 3.1, 5.3 and 10.2). <c>AcquireSandbox</c> runs, in order:
/// <list type="number">
/// <item>reuse a ready pod already prepared for the same (run, attempt), and destroy every other pod of the run (older
/// attempts are superseded);</item>
/// <item>build or reuse the git bundle at the pinned SHA (outside the pod);</item>
/// <item>create the pod with mirror egress for the restore;</item>
/// <item><c>Bind</c> with only the run-token hash and the policy's PHI-fixture deny-list, stream the bundle,
/// <c>Materialize</c> and check HEAD;</item>
/// <item>apply the stored patch (resume, next attempt or a changeset under verification);</item>
/// <item><c>dotnet restore</c> against the mirror (locked mode where lock files exist), controller-driven;</item>
/// <item>remove mirror egress (unless the Implementer's plan lists new dependencies) and wait until <c>sandboxd</c>
/// reports the lock, all before the agent's first turn.</item>
/// </list>
/// Any failure destroys the pod before the error propagates. A retried agent attempt re-acquires through
/// <see cref="ReacquireAsync"/> (spec Section 5.4 Resume). Acquires of one run are serialized in this process.
/// </summary>
public sealed class SandboxLifecycle(
    ISandboxProvisioner provisioner,
    IRepoFetcher fetcher,
    SandboxdConnector connector,
    IArtifactStore artifacts,
    IPolicySource policy,
    IOptions<SandboxOptions> options,
    TimeProvider time,
    ILogger<SandboxLifecycle> logger)
{
    private static readonly TimeSpan StatusPoll = TimeSpan.FromSeconds(1);

    /// <summary>At most this many writable globs per pod.</summary>
    public const int MaxWritableGlobs = 200;

    private readonly KeyedLock _runs = new();

    /// <summary>
    /// The default writable globs per mode: the Reproducer's <c>tests/**</c>, and <c>**</c> for a Writable pod whose request
    /// carries no <see cref="SandboxRequest.WritableScope"/> (the Implementer's PEP and <c>ValidateChangeset</c> still
    /// enforce scope, and <c>sandboxd</c> always denies <c>.git</c>, escapes and special files).
    /// </summary>
    public static IReadOnlyList<string> WritableGlobs(SandboxMode mode) => mode switch
    {
        SandboxMode.TestsOverlay => ["tests/**"],
        SandboxMode.Writable => ["**"],
        _ => [],
    };

    /// <summary>
    /// The writable globs bound for <paramref name="request"/> (spec Section 5.3): a Writable pod binds its
    /// <see cref="SandboxRequest.WritableScope"/> (the approved scope plus tests) when one is set, so writes and the
    /// extracted changeset stay inside it; otherwise the mode's default. A scope on another mode, or an invalid glob, is a
    /// non-retryable <c>BadRequest</c>.
    /// </summary>
    public static IReadOnlyList<string> WritableGlobs(SandboxRequest request)
    {
        if (request.WritableScope.Count == 0) return WritableGlobs(request.Mode);
        if (request.Mode != SandboxMode.Writable) throw BadRequest("A writable scope applies only to Writable sandboxes");
        if (request.WritableScope.Count > MaxWritableGlobs || !request.WritableScope.All(IsValidGlob)) throw BadRequest("Invalid writable scope");
        return request.WritableScope.Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// True for a repo-relative glob <c>sandboxd</c> accepts: 1 to 512 characters, no leading <c>/</c>, no <c>..</c>
    /// segment, backslash or control character.
    /// </summary>
    public static bool IsValidGlob(string glob) =>
        glob.Length is > 0 and <= 512 && glob[0] != '/' && !glob.Any(c => c == '\\' || char.IsControl(c)) && !glob.Split('/').Contains("..");

    /// <summary>
    /// The PHI-fixture deny-list sent in every <c>Bind</c> (<c>BindRequest.denied_read_globs</c>): <c>tool-policy.yaml</c>
    /// <c>phiFixtureDenyList</c> of the current policy release (spec Sections 5.3 and 9.1; finding HYG-1). <c>sandboxd</c>
    /// refuses reads of matching files on their resolved real path. An invalid list is a non-retryable <c>BadRequest</c>,
    /// so no pod is ever bound without it.
    /// </summary>
    public IReadOnlyList<string> DeniedReadGlobs()
    {
        List<string> globs = policy.Current.Tools.PhiFixtureDenyList.Distinct(StringComparer.Ordinal).ToList();
        if (globs.Count > MaxDeniedReadGlobs || !globs.All(IsValidDeniedReadGlob))
            throw BadRequest("The policy's PHI-fixture deny-list (tool-policy.yaml phiFixtureDenyList) is invalid");
        return globs;
    }

    /// <summary>At most this many deny-list patterns per pod (the <c>sandboxd</c> limit).</summary>
    public const int MaxDeniedReadGlobs = 100;

    /// <summary>
    /// True for a deny-list pattern <c>sandboxd</c> accepts: 1 to 512 characters naming something below the root, no
    /// <c>..</c> segment, backslash or control character; a leading <c>/</c> (an anchor in the policy dialect) is allowed.
    /// </summary>
    public static bool IsValidDeniedReadGlob(string glob) =>
        glob.Length is > 0 and <= 512 && glob.Trim().Trim('/').Length > 0 && !glob.Any(c => c == '\\' || char.IsControl(c))
        && !glob.Split('/').Select(s => s.Trim()).Contains("..");

    /// <summary><c>AcquireSandbox</c>.</summary>
    public async Task<SandboxLease> AcquireAsync(SandboxRequest request, CancellationToken cancellationToken)
    {
        if (request.Attempt < 1) throw BadRequest("Attempt must be at least 1");
        using (await _runs.EnterAsync(request.RunId, cancellationToken))
        {
            IReadOnlyList<ProvisionedSandbox> existing = await provisioner.ListAsync(new SandboxQuery(RunId: request.RunId), cancellationToken);
            return await AcquireAsync(request, existing, cancellationToken);
        }
    }

    /// <summary>
    /// <c>POST /internal/sandboxes/reacquire</c> (spec Section 5.4 Resume): rebuilds the agent run's sandbox for a retried
    /// attempt from the base SHA plus the workspace patch, binds it to the new attempt and deletes the older attempts'
    /// pods. Refusals are values (<see cref="SandboxAttemptApi"/>): the run does not match the previous lease, or its
    /// pods belong to another case or mode, or the attempt is not newer than the lease or than a pod the run already
    /// holds. Idempotent for (run, attempt): a ready pod of the same attempt is returned as is.
    /// </summary>
    public async Task<SandboxReacquireOutcome> ReacquireAsync(SandboxReacquireRequest request, CancellationToken cancellationToken)
    {
        if (request.Refusal() is { } refusal) return SandboxReacquireOutcome.Refused(refusal);
        // TODO(spec §5.4): the check and the rebuild are atomic per controller process only; replicas rely on Temporal
        // running one attempt at a time (heartbeat timeout) and on sandboxd rejecting older attempts.
        using (await _runs.EnterAsync(request.AgentRunId, cancellationToken))
        {
            IReadOnlyList<ProvisionedSandbox> existing = await provisioner.ListAsync(new SandboxQuery(RunId: request.AgentRunId), cancellationToken);
            if (existing.Any(s => s.Tenant != request.Scope.Tenant || s.CaseId != request.Scope.CaseId || s.Mode != request.PreviousLease.Mode))
                return SandboxReacquireOutcome.Refused(SandboxAttemptApi.RunMismatch);
            if (existing.Any(s => s.Attempt > request.NewAttempt)) return SandboxReacquireOutcome.Refused(SandboxAttemptApi.StaleAttempt);
            return SandboxReacquireOutcome.Bound(await AcquireAsync(request.ToSandboxRequest(), existing, cancellationToken));
        }
    }

    /// <summary>
    /// The lease of the pod <paramref name="lease"/>'s run is bound to now: a retried attempt may have re-acquired a newer
    /// pod (<see cref="ReacquireAsync"/>), and <c>sandboxd</c> refuses the older attempt. Falls back to
    /// <paramref name="lease"/> when the run holds no newer ready pod of the case.
    /// </summary>
    public async Task<SandboxLease> CurrentLeaseAsync(ArtifactScope scope, SandboxLease lease, CancellationToken cancellationToken)
    {
        IReadOnlyList<ProvisionedSandbox> pods = await provisioner.ListAsync(new SandboxQuery(scope.Tenant, scope.CaseId, lease.RunId), cancellationToken);
        ProvisionedSandbox? current = pods.Where(s => s.Ready && s.Mode == lease.Mode && s.Attempt >= lease.Attempt).MaxBy(s => s.Attempt);
        return current is null || current.SandboxId == lease.SandboxId ? lease : ToLease(current);
    }

    private async Task<SandboxLease> AcquireAsync(SandboxRequest request, IReadOnlyList<ProvisionedSandbox> existing, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> writable = WritableGlobs(request);
        IReadOnlyList<string> denied = DeniedReadGlobs();
        ProvisionedSandbox? reusable = existing.FirstOrDefault(s => s.Attempt == request.Attempt && s.Ready && s.ExpiresAt > time.GetUtcNow() && s.Mode == request.Mode);
        foreach (ProvisionedSandbox stale in existing.Where(s => s != reusable)) await DestroyAsync(stale);
        if (reusable is not null) return ToLease(reusable);

        var clock = Stopwatch.StartNew();
        RepoBundle bundle = await fetcher.GetBundleAsync(request.Pin.Repo, request.Pin.BaseSha, cancellationToken);
        byte[]? patch = request.PatchRef is null ? null : PatchContent(request.PatchRef, await artifacts.GetContentAsync(request.PatchRef, cancellationToken));
        string sandboxId = "sbx-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6));
        DateTimeOffset expiresAt = time.GetUtcNow() + options.Value.MaxLifetime;
        var podRequest = new SandboxPodRequest(sandboxId, request.Scope.Tenant, request.Scope.CaseId, request.RunId, request.Attempt, request.Mode, expiresAt, MirrorEgress: true);

        ProvisionedSandbox sandbox = await provisioner.CreateAsync(podRequest, cancellationToken);
        try
        {
            await PrepareAsync(sandbox, request, writable, denied, bundle, patch, cancellationToken);
            await provisioner.MarkReadyAsync(sandbox, cancellationToken);
        }
        catch (Exception e)
        {
            ControllerLog.AcquireFailed(logger, sandboxId, e is ApplicationFailureException a ? a.ErrorType ?? e.GetType().Name : e.GetType().Name);
            await DestroyAsync(sandbox);
            throw;
        }

        AutoDevTelemetry.SandboxStartup.Record(clock.Elapsed.TotalSeconds);
        ControllerLog.Acquired(logger, sandboxId, request.Attempt, request.Mode.ToString(), clock.Elapsed.TotalSeconds);
        return ToLease(sandbox);
    }

    /// <summary><c>ReleaseSandbox</c>: one sandbox of the case, or all of them; releasing a destroyed pod is a no-op.</summary>
    public async Task ReleaseAsync(SandboxReleaseRequest request, CancellationToken cancellationToken)
    {
        IReadOnlyList<ProvisionedSandbox> sandboxes = await provisioner.ListAsync(new SandboxQuery(request.Tenant, request.CaseId), cancellationToken);
        foreach (ProvisionedSandbox sandbox in sandboxes.Where(s => request.SandboxId is null || s.SandboxId == request.SandboxId))
        {
            await DestroyAsync(sandbox);
            ControllerLog.Released(logger, sandbox.SandboxId);
        }
    }

    /// <summary>A controller-side session on a leased sandbox, with the lease's run and attempt.</summary>
    public Task<SandboxdSession> OpenAsync(SandboxLease lease, CancellationToken cancellationToken) =>
        connector.OpenAsync(lease.Endpoint, lease.SandboxId, lease.RunId, lease.Attempt, cancellationToken);

    /// <summary>
    /// The workspace patch carried by a stored artifact: <c>agent.workspace_patch</c> (the checkpoint's <c>PatchRef</c>),
    /// <c>repro.patch</c> and <c>impl.changeset</c> are diffs; an older <c>agent.checkpoint</c> carries it base64-encoded
    /// in <c>workspacePatch</c>.
    /// </summary>
    public static byte[] PatchContent(ArtifactRef patchRef, byte[] content)
    {
        switch (patchRef.Type)
        {
            case ArtifactTypes.AgentWorkspacePatch or ArtifactTypes.ReproPatch or ArtifactTypes.ImplChangeset:
                return content;
            case ArtifactTypes.AgentCheckpoint:
                // TODO(spec §5.4): drop this fallback once the harness (G3) references the patch as agent.workspace_patch.
                using (JsonDocument checkpoint = JsonDocument.Parse(content))
                    return checkpoint.RootElement.TryGetProperty("workspacePatch", out JsonElement patch) && patch.ValueKind == JsonValueKind.String
                        ? Convert.FromBase64String(patch.GetString()!)
                        : [];
            default:
                throw new ApplicationFailureException("The patch artifact type carries no workspace patch", errorType: ErrorTypes.UnsupportedPatch, nonRetryable: true);
        }
    }

    private async Task PrepareAsync(ProvisionedSandbox sandbox, SandboxRequest request, IReadOnlyList<string> writable, IReadOnlyList<string> denied,
        RepoBundle bundle, byte[]? patch, CancellationToken cancellationToken)
    {
        SandboxdSession session = await connector.OpenAsync(sandbox.Endpoint, sandbox.SandboxId, request.RunId, request.Attempt, cancellationToken);
        var bind = new BindRequest
        {
            Context = session.BindContext(),
            RunTokenSha256 = session.RunTokenSha256,
            Mode = ToProto(request.Mode),
            ExpiresUnixSeconds = sandbox.ExpiresAt.ToUnixTimeSeconds(),
        };
        bind.WritableGlobs.AddRange(writable);
        bind.DeniedReadGlobs.AddRange(denied);
        await session.Client.BindAsync(bind, cancellationToken: cancellationToken);

        await provisioner.UploadBundleAsync(sandbox, bundle.BundleRef, bundle.Path, cancellationToken);
        MaterializeReply materialized = await session.Client.MaterializeAsync(new MaterializeRequest
        {
            Context = session.Context(),
            BundleRef = bundle.BundleRef,
            BundleSha256 = bundle.Sha256,
            BaseSha = request.Pin.BaseSha,
        }, cancellationToken: cancellationToken);
        if (!string.Equals(materialized.HeadSha, request.Pin.BaseSha, StringComparison.OrdinalIgnoreCase))
            throw new ApplicationFailureException("The workspace is not at the pinned SHA", errorType: ErrorTypes.MaterializeFailed);

        if (patch is not null)
        {
            ApplyPatchReply applied = await session.Client.ApplyPatchAsync(new ApplyPatchRequest
            {
                Context = session.Context(),
                Patch = ByteString.CopyFrom(patch),
                PatchSha256 = Convert.ToHexStringLower(SHA256.HashData(patch)),
            }, cancellationToken: cancellationToken);
            if (!applied.Applied) throw new ApplicationFailureException("The stored patch does not apply on the pinned SHA", errorType: ErrorTypes.PatchConflict, nonRetryable: true);
        }

        ExecReply restore = await ActivityScope.WithHeartbeatsAsync("restore", ct =>
            session.Client.RestoreAsync(new RestoreRequest { Context = session.Context(), LockedMode = true }, cancellationToken: ct).ResponseAsync);
        if (restore.ExitCode != 0) throw new ApplicationFailureException("dotnet restore failed", errorType: ErrorTypes.RestoreFailed);

        bool keepMirror = request.AllowMirrorEgress && request.Mode == SandboxMode.Writable;
        if (!keepMirror)
        {
            await provisioner.SetMirrorEgressAsync(sandbox, allowed: false, cancellationToken);
            if (provisioner.EnforcesEgress) await WaitForEgressLockAsync(session, cancellationToken);
        }
    }

    private async Task WaitForEgressLockAsync(SandboxdSession session, CancellationToken cancellationToken)
    {
        DateTimeOffset deadline = time.GetUtcNow() + options.Value.EgressLockTimeout;
        while (time.GetUtcNow() < deadline)
        {
            StatusReply status = await session.Client.StatusAsync(new StatusRequest { Context = session.Context() }, cancellationToken: cancellationToken);
            if (status.EgressLocked) return;
            await Task.Delay(StatusPoll, time, cancellationToken);
        }
        throw new ApplicationFailureException("Deny-all egress did not take effect", errorType: ErrorTypes.EgressNotLocked);
    }

    private async Task DestroyAsync(ProvisionedSandbox sandbox)
    {
        // Never skipped for cancellation: a half-prepared pod must not outlive the attempt.
        await provisioner.DeleteAsync(sandbox.SandboxId, CancellationToken.None);
        if (sandbox.Endpoint.Length > 0) connector.Forget(sandbox.Endpoint);
    }

    private static ApplicationFailureException BadRequest(string message) =>
        new(message, errorType: ErrorTypes.BadRequest, nonRetryable: true);

    private static SandboxLease ToLease(ProvisionedSandbox sandbox) =>
        new(sandbox.SandboxId, sandbox.Endpoint, sandbox.Mode, sandbox.RunId, sandbox.Attempt, sandbox.ExpiresAt, sandbox.ImageDigest);

    private static WorkspaceMode ToProto(SandboxMode mode) => mode switch
    {
        SandboxMode.ReadOnly => WorkspaceMode.ReadOnly,
        SandboxMode.TestsOverlay => WorkspaceMode.TestsOverlay,
        SandboxMode.Writable => WorkspaceMode.Writable,
        _ => WorkspaceMode.Verify,
    };
}
