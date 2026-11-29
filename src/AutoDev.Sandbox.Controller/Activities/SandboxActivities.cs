using System.Security.Cryptography;
using System.Text.Json;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Data.Artifacts;
using AutoDev.Sandbox.Controller.Client;
using AutoDev.Sandbox.Controller.Lifecycle;
using AutoDev.Sandbox.Controller.Repos;
using AutoDev.Sandbox.Protocol;
using Temporalio.Exceptions;

namespace AutoDev.Sandbox.Controller.Activities;

/// <summary>
/// <see cref="ISandboxActivities"/> on <c>autodev.sandbox</c> (spec Sections 2.3 rows 12 to 16, 3.1 and 5.3), run by the
/// sandbox controller and <c>repo-fetcher</c>. Registered by interface type (F-NOTES), so the <c>[Activity]</c>
/// attributes come from the contract.
/// </summary>
public sealed class SandboxActivities(
    SandboxLifecycle lifecycle,
    IRepoFetcher fetcher,
    GitProcess git,
    BundleCache cache,
    IArtifactStore artifacts,
    ArtifactWriter writer,
    TimeProvider time) : ISandboxActivities
{
    /// <inheritdoc />
    public Task<SandboxLease> AcquireSandboxAsync(SandboxRequest request) =>
        ActivityScope.WithHeartbeatsAsync("acquire", ct => lifecycle.AcquireAsync(request, ct));

    /// <inheritdoc />
    public Task ReleaseSandboxAsync(SandboxReleaseRequest request) => lifecycle.ReleaseAsync(request, ActivityScope.CancellationToken);

    /// <inheritdoc />
    public Task<RepoPin> PinRepoAsync(PinRepoRequest request) => ActivityScope.WithHeartbeatsAsync("pin", async ct =>
    {
        string sha = await fetcher.ResolveBranchAsync(request.Repo, request.BaseBranch, ct);
        RepoBundle bundle = await fetcher.GetBundleAsync(request.Repo, sha, ct);
        DateTimeOffset pinnedAt = time.GetUtcNow();
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 1,
            repo = request.Repo.FullName(),
            baseBranch = request.BaseBranch,
            baseSha = sha,
            pinnedAt,
            bundleSha256 = bundle.Sha256,
            bundleBytes = bundle.Length,
        }, ArtifactJson.Options);
        ArtifactRef pinRef = await writer.WriteAsync(request.Scope, ArtifactTypes.RepoPin, "PinRepo", body, null, ct);
        return new RepoPin(request.Repo, request.BaseBranch, sha, pinnedAt, pinRef);
    });

    /// <inheritdoc />
    public Task<ArtifactRef> BuildRepoMapAsync(RepoMapRequest request) => ActivityScope.WithHeartbeatsAsync("repo-map", async ct =>
    {
        string cached = cache.RepoMapPath(request.Pin.Repo, request.Pin.BaseSha);
        byte[] body;
        if (File.Exists(cached))
        {
            body = await File.ReadAllBytesAsync(cached, ct);
        }
        else
        {
            string bare = await fetcher.GetBareRepoAsync(request.Pin.Repo, request.Pin.BaseSha, ct);
            string tree = await git.RunCheckedAsync(bare, ["ls-tree", "-r", "-l", "-z", request.Pin.BaseSha], ct);
            body = RepoMapBuilder.Build(request.Pin.Repo, request.Pin.BaseSha, RepoMapBuilder.ParseLsTree(tree));
            string temp = cache.TempPath(request.Pin.Repo, ".json");
            await File.WriteAllBytesAsync(temp, body, ct);
            File.Move(temp, cached, overwrite: true);
        }
        IReadOnlyList<ArtifactRef>? inputs = request.Pin.PinRef is { } pinRef ? [pinRef] : null;
        return await writer.WriteAsync(request.Scope, ArtifactTypes.RepoMap, "BuildRepoMap", body, inputs, ct);
    });

    /// <inheritdoc />
    public async Task<EvidenceValidation> ValidateEvidenceAsync(EvidenceValidationRequest request)
    {
        CancellationToken ct = ActivityScope.CancellationToken;
        byte[] report = await artifacts.GetContentAsync(request.ReportRef, ct);
        string bare = await fetcher.GetBareRepoAsync(request.Pin.Repo, request.Pin.BaseSha, ct);
        EvidenceCheck check;
        try
        {
            check = await EvidenceValidator.ValidateAsync(report, request.Pin.BaseSha, new GitRepoSnapshot(git, bare, request.Pin.BaseSha), ct);
        }
        catch (JsonException)
        {
            throw new ApplicationFailureException("The report is not valid JSON", errorType: ErrorTypes.SchemaInvalid, nonRetryable: true);
        }
        ArtifactRef validation = await writer.WriteAsync(request.Scope, ArtifactTypes.InvestigationValidation, "ValidateEvidence",
            EvidenceValidator.ToJson(check, request.Pin, request.ReportRef), [request.ReportRef], ct);
        return new EvidenceValidation(check.Valid.Count, check.Dropped.Count, validation);
    }

    /// <summary>
    /// <c>ExtractChangeset</c> from the pod the run is bound to now: when a retried agent attempt re-acquired the sandbox,
    /// the lease in the request names the superseded attempt, which <c>sandboxd</c> would refuse.
    /// </summary>
    public async Task<ChangesetExtraction> ExtractChangesetAsync(ChangesetExtractionRequest request)
    {
        CancellationToken ct = ActivityScope.CancellationToken;
        SandboxLease lease = await lifecycle.CurrentLeaseAsync(request.Scope, request.Sandbox, ct);
        SandboxdSession session = await lifecycle.OpenAsync(lease, ct);
        ChangesetReply reply = await session.Client.ExtractChangesetAsync(new ExtractChangesetRequest { Context = session.Context() }, cancellationToken: ct);
        byte[] diff = reply.Diff.ToByteArray();
        if (!string.Equals(Convert.ToHexStringLower(SHA256.HashData(diff)), reply.DiffSha256, StringComparison.OrdinalIgnoreCase))
            throw new ApplicationFailureException("The changeset does not match its hash", errorType: ErrorTypes.HashMismatch);
        ArtifactRef changeset = await writer.WriteAsync(request.Scope, ArtifactTypes.ImplChangeset, "ExtractChangeset", diff, null, ct);
        int diffLines = reply.Files.Sum(f => f.AddedLines + f.RemovedLines);
        return new ChangesetExtraction(changeset, reply.Files.Count, diffLines);
    }
}
