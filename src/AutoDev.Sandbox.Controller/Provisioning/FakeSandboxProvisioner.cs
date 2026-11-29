using System.Collections.Concurrent;

namespace AutoDev.Sandbox.Controller.Provisioning;

/// <summary>
/// In-memory provisioner for tests (<c>AutoDev:Sandbox:Provisioner</c> = <c>Fake</c>): records sandboxes, uploads and
/// egress changes without running <c>sandboxd</c>. Never registered in Production.
/// </summary>
public sealed class FakeSandboxProvisioner : ISandboxProvisioner
{
    private readonly ConcurrentDictionary<string, ProvisionedSandbox> _sandboxes = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, bool> _mirrorEgress = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<(string SandboxId, string BundleRef)> _uploads = new();

    /// <inheritdoc />
    public bool EnforcesEgress => false;

    /// <summary>Bundles streamed so far.</summary>
    public IReadOnlyCollection<(string SandboxId, string BundleRef)> Uploads => _uploads.ToArray();

    /// <summary>True when the sandbox currently has mirror egress.</summary>
    public bool HasMirrorEgress(string sandboxId) => _mirrorEgress.GetValueOrDefault(sandboxId);

    /// <summary>Adds an existing sandbox (for reaper and release tests).</summary>
    public void Seed(ProvisionedSandbox sandbox) => _sandboxes[sandbox.SandboxId] = sandbox;

    /// <inheritdoc />
    public Task<ProvisionedSandbox> CreateAsync(SandboxPodRequest request, CancellationToken cancellationToken)
    {
        var sandbox = new ProvisionedSandbox(request.SandboxId, $"fake://{request.SandboxId}", "fake", request.Tenant, request.CaseId,
            request.RunId, request.Attempt, request.Mode, request.ExpiresAt, Ready: false);
        _sandboxes[request.SandboxId] = sandbox;
        _mirrorEgress[request.SandboxId] = request.MirrorEgress;
        return Task.FromResult(sandbox);
    }

    /// <inheritdoc />
    public Task UploadBundleAsync(ProvisionedSandbox sandbox, string bundleRef, string bundlePath, CancellationToken cancellationToken)
    {
        _uploads.Enqueue((sandbox.SandboxId, bundleRef));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task SetMirrorEgressAsync(ProvisionedSandbox sandbox, bool allowed, CancellationToken cancellationToken)
    {
        _mirrorEgress[sandbox.SandboxId] = allowed;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task MarkReadyAsync(ProvisionedSandbox sandbox, CancellationToken cancellationToken)
    {
        _sandboxes.AddOrUpdate(sandbox.SandboxId, sandbox with { Ready = true }, (_, existing) => existing with { Ready = true });
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ProvisionedSandbox>> ListAsync(SandboxQuery query, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ProvisionedSandbox>>(_sandboxes.Values.Where(query.Matches).OrderBy(s => s.SandboxId, StringComparer.Ordinal).ToList());

    /// <inheritdoc />
    public Task DeleteAsync(string sandboxId, CancellationToken cancellationToken)
    {
        _sandboxes.TryRemove(sandboxId, out _);
        _mirrorEgress.TryRemove(sandboxId, out _);
        return Task.CompletedTask;
    }
}
