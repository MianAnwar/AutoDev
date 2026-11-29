namespace AutoDev.Sandbox.Controller.Provisioning;

/// <summary>
/// Creates and destroys single-use sandboxes (spec Sections 3.1 and 10.1). Implementations: Kata pods on Kubernetes
/// (<see cref="KubernetesSandboxProvisioner"/>), a local process or container (<see cref="LocalSandboxProvisioner"/>), and
/// an in-memory fake for tests (<see cref="FakeSandboxProvisioner"/>).
/// </summary>
public interface ISandboxProvisioner
{
    /// <summary>True when the provisioner enforces network policy, so the egress lock must be confirmed.</summary>
    bool EnforcesEgress { get; }

    /// <summary>Creates the sandbox and returns once <c>sandboxd</c> accepts connections.</summary>
    Task<ProvisionedSandbox> CreateAsync(SandboxPodRequest request, CancellationToken cancellationToken);

    /// <summary>Streams a git bundle into the sandbox inbox as <paramref name="bundleRef"/> (no network inside the pod).</summary>
    Task UploadBundleAsync(ProvisionedSandbox sandbox, string bundleRef, string bundlePath, CancellationToken cancellationToken);

    /// <summary>Allows or removes egress to the NuGet mirror (deny-all otherwise).</summary>
    Task SetMirrorEgressAsync(ProvisionedSandbox sandbox, bool allowed, CancellationToken cancellationToken);

    /// <summary>Marks the sandbox ready, so a retried acquire for the same run and attempt returns it.</summary>
    Task MarkReadyAsync(ProvisionedSandbox sandbox, CancellationToken cancellationToken);

    /// <summary>Sandboxes matching <paramref name="query"/>.</summary>
    Task<IReadOnlyList<ProvisionedSandbox>> ListAsync(SandboxQuery query, CancellationToken cancellationToken);

    /// <summary>Destroys a sandbox; deleting one that is already gone is a no-op.</summary>
    Task DeleteAsync(string sandboxId, CancellationToken cancellationToken);
}
