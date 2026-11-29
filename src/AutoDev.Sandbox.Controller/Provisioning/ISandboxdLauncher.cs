namespace AutoDev.Sandbox.Controller.Provisioning;

/// <summary>Starts a local <c>sandboxd</c> for <see cref="LocalSandboxProvisioner"/>: a process, a container or (in tests) in-process.</summary>
public interface ISandboxdLauncher
{
    /// <summary>Starts <c>sandboxd</c> over the given folders and returns once it accepts connections.</summary>
    Task<LaunchedSandboxd> StartAsync(LocalSandboxdSpec spec, CancellationToken cancellationToken);
}
