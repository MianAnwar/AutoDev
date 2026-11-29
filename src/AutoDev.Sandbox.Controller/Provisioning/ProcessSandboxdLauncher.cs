using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Options;

namespace AutoDev.Sandbox.Controller.Provisioning;

/// <summary>
/// Local mode: runs the built <c>sandboxd</c> assembly as a child process on a loopback port with plain HTTP/2. There is
/// no VM, network policy or read-only root here; it exists so the whole flow runs on a laptop.
/// </summary>
public sealed class ProcessSandboxdLauncher(IOptions<SandboxOptions> options) : ISandboxdLauncher
{
    /// <inheritdoc />
    public async Task<LaunchedSandboxd> StartAsync(LocalSandboxdSpec spec, CancellationToken cancellationToken)
    {
        string assembly = options.Value.SandboxdAssemblyPath ?? throw new InvalidOperationException("AutoDev:Sandbox:SandboxdAssemblyPath is required for the Process launcher");
        string dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";
        int port = LocalEndpoints.FreePort();
        var info = new ProcessStartInfo(dotnet) { UseShellExecute = false, RedirectStandardOutput = false, RedirectStandardError = false };
        info.ArgumentList.Add(assembly);
        info.Environment["AutoDev__Mode"] = "Local";
        info.Environment["AutoDev__Sandboxd__SandboxId"] = spec.SandboxId;
        info.Environment["AutoDev__Sandboxd__WorkspaceRoot"] = spec.WorkspaceRoot;
        info.Environment["AutoDev__Sandboxd__InboxRoot"] = spec.InboxRoot;
        info.Environment["AutoDev__Sandboxd__ScratchRoot"] = spec.ScratchRoot;
        info.Environment["AutoDev__Sandboxd__Port"] = port.ToString(CultureInfo.InvariantCulture);
        info.Environment["AutoDev__Sandboxd__ToolPaths__dotnet"] = dotnet;

        var process = Process.Start(info) ?? throw new InvalidOperationException("sandboxd did not start");
        string endpoint = $"http://127.0.0.1:{port.ToString(CultureInfo.InvariantCulture)}";
        try
        {
            await LocalEndpoints.WaitHealthyAsync(endpoint, () => process.HasExited, cancellationToken);
        }
        catch
        {
            await StopAsync(process);
            throw;
        }
        return new LaunchedSandboxd(endpoint, "local-process", () => StopAsync(process));
    }

    private static async ValueTask StopAsync(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
        }
        finally
        {
            process.Dispose();
        }
    }
}
