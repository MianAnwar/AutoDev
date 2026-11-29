using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Options;

namespace AutoDev.Sandbox.Controller.Provisioning;

/// <summary>
/// Local mode: runs the <c>sandboxd</c> image (deploy/sandbox/Dockerfile) with a read-only root filesystem, non-root,
/// no capabilities and no privilege escalation, publishing plain HTTP/2 on a loopback port. Docker's default network
/// is not deny-all, so egress is not enforced locally.
/// </summary>
public sealed class DockerSandboxdLauncher(IOptions<SandboxOptions> options) : ISandboxdLauncher
{
    private static readonly TimeSpan DockerTimeout = TimeSpan.FromMinutes(2);

    /// <inheritdoc />
    public async Task<LaunchedSandboxd> StartAsync(LocalSandboxdSpec spec, CancellationToken cancellationToken)
    {
        string image = options.Value.LocalImage ?? throw new InvalidOperationException("AutoDev:Sandbox:LocalImage is required for the Docker launcher");
        int port = LocalEndpoints.FreePort();
        string container = "autodev-" + spec.SandboxId;
        // VERIFY(spec §11.6): exercised manually with Docker; the automated tests use the in-process launcher.
        await DockerAsync(cancellationToken,
            "run", "-d", "--rm", "--name", container, "--read-only", "--tmpfs", "/tmp:rw,size=4g",
            "--user", "10001:10001", "--cap-drop", "ALL", "--security-opt", "no-new-privileges",
            "-v", $"{spec.WorkspaceRoot}:/workspace", "-v", $"{spec.InboxRoot}:/sandbox/inbox",
            "-p", $"127.0.0.1:{port.ToString(CultureInfo.InvariantCulture)}:8443",
            "-e", "AutoDev__Mode=Local", "-e", "AutoDev__Sandboxd__LocalListenAddress=0.0.0.0",
            "-e", $"AutoDev__Sandboxd__SandboxId={spec.SandboxId}", image);
        string endpoint = $"http://127.0.0.1:{port.ToString(CultureInfo.InvariantCulture)}";
        try
        {
            await LocalEndpoints.WaitHealthyAsync(endpoint, () => false, cancellationToken);
        }
        catch
        {
            await DockerAsync(CancellationToken.None, "rm", "-f", container);
            throw;
        }
        return new LaunchedSandboxd(endpoint, image, async () => await DockerAsync(CancellationToken.None, "rm", "-f", container));
    }

    private static async Task DockerAsync(CancellationToken cancellationToken, params string[] arguments)
    {
        var info = new ProcessStartInfo("docker") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in arguments) info.ArgumentList.Add(argument);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("docker did not start");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(DockerTimeout);
        Task<string> stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
        Task<string> stderr = process.StandardError.ReadToEndAsync(timeout.Token);
        await process.WaitForExitAsync(timeout.Token);
        await Task.WhenAll(stdout, stderr);
        if (process.ExitCode != 0) throw new InvalidOperationException($"docker {arguments[0]} failed with exit code {process.ExitCode}");
    }
}
