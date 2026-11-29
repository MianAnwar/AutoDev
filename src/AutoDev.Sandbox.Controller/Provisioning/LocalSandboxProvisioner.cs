using System.Collections.Concurrent;
using Microsoft.Extensions.Options;

namespace AutoDev.Sandbox.Controller.Provisioning;

/// <summary>
/// Local mode (<c>AutoDev:Mode</c> = Local): one <c>sandboxd</c> per sandbox against a temp workspace, started by an
/// <see cref="ISandboxdLauncher"/>. Bundles are copied into the inbox folder. There is no Kata VM and no network policy,
/// so <see cref="EnforcesEgress"/> is false and the controller does not wait for an egress lock.
/// </summary>
public sealed class LocalSandboxProvisioner(ISandboxdLauncher launcher, IOptions<SandboxOptions> options) : ISandboxProvisioner, IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, LocalSandbox> _sandboxes = new(StringComparer.Ordinal);
    private readonly string _root = options.Value.LocalRoot ?? Path.Join(Path.GetTempPath(), "autodev-sandboxes");

    /// <inheritdoc />
    public bool EnforcesEgress => false;

    /// <inheritdoc />
    public async Task<ProvisionedSandbox> CreateAsync(SandboxPodRequest request, CancellationToken cancellationToken)
    {
        string folder = Path.Join(_root, SandboxLabels.RequireValue(request.SandboxId, nameof(request.SandboxId)));
        var spec = new LocalSandboxdSpec(request.SandboxId, Path.Join(folder, "workspace"), Path.Join(folder, "inbox"), Path.Join(folder, "scratch"));
        Directory.CreateDirectory(spec.WorkspaceRoot);
        Directory.CreateDirectory(spec.InboxRoot);
        Directory.CreateDirectory(spec.ScratchRoot);
        LaunchedSandboxd launched = await launcher.StartAsync(spec, cancellationToken);
        var sandbox = new ProvisionedSandbox(request.SandboxId, launched.Endpoint, launched.ImageDigest, request.Tenant, request.CaseId,
            request.RunId, request.Attempt, request.Mode, request.ExpiresAt, Ready: false);
        _sandboxes[request.SandboxId] = new LocalSandbox(sandbox, launched, folder, spec.InboxRoot);
        return sandbox;
    }

    /// <inheritdoc />
    public Task UploadBundleAsync(ProvisionedSandbox sandbox, string bundleRef, string bundlePath, CancellationToken cancellationToken)
    {
        LocalSandbox local = Get(sandbox.SandboxId);
        File.Copy(bundlePath, Path.Join(local.Inbox, Path.GetFileName(bundleRef)), overwrite: true);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task SetMirrorEgressAsync(ProvisionedSandbox sandbox, bool allowed, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task MarkReadyAsync(ProvisionedSandbox sandbox, CancellationToken cancellationToken)
    {
        LocalSandbox local = Get(sandbox.SandboxId);
        _sandboxes[sandbox.SandboxId] = local with { Sandbox = local.Sandbox with { Ready = true } };
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ProvisionedSandbox>> ListAsync(SandboxQuery query, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ProvisionedSandbox>>(_sandboxes.Values.Select(s => s.Sandbox).Where(query.Matches).ToList());

    /// <inheritdoc />
    public async Task DeleteAsync(string sandboxId, CancellationToken cancellationToken)
    {
        if (!_sandboxes.TryRemove(sandboxId, out LocalSandbox? local)) return;
        await local.Launched.DisposeAsync();
        if (Directory.Exists(local.Folder)) Directory.Delete(local.Folder, recursive: true);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        foreach (string sandboxId in _sandboxes.Keys) await DeleteAsync(sandboxId, CancellationToken.None);
    }

    private LocalSandbox Get(string sandboxId) =>
        _sandboxes.TryGetValue(sandboxId, out LocalSandbox? local) ? local : throw new InvalidOperationException("Unknown local sandbox");

    private sealed record LocalSandbox(ProvisionedSandbox Sandbox, LaunchedSandboxd Launched, string Folder, string Inbox);
}
