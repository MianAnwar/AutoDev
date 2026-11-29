extern alias sandboxd;

using AutoDev.Sandbox.Controller.Provisioning;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using sandboxd::AutoDev.Sandbox.Daemon;

namespace AutoDev.Sandbox.Tests.Support;

/// <summary>
/// Runs the real <c>sandboxd</c> host in the test process (Local mode, plain HTTP/2 on a free loopback port), so the
/// Local provisioner and the gRPC contract are exercised end to end. <c>dotnet</c> maps to <c>/bin/true</c>, which keeps
/// the controller's restore step fast and offline.
/// </summary>
public sealed class InProcessSandboxdLauncher : ISandboxdLauncher
{
    /// <inheritdoc />
    public async Task<LaunchedSandboxd> StartAsync(LocalSandboxdSpec spec, CancellationToken cancellationToken)
    {
        WebApplication app = SandboxdApp.Build([], builder => builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AutoDev:Mode"] = "Local",
            ["AutoDev:Sandboxd:SandboxId"] = spec.SandboxId,
            ["AutoDev:Sandboxd:WorkspaceRoot"] = spec.WorkspaceRoot,
            ["AutoDev:Sandboxd:InboxRoot"] = spec.InboxRoot,
            ["AutoDev:Sandboxd:ScratchRoot"] = spec.ScratchRoot,
            ["AutoDev:Sandboxd:Port"] = "0",
            ["AutoDev:Sandboxd:ToolPaths:dotnet"] = "/bin/true",
            ["Logging:LogLevel:Default"] = "Warning",
        }));
        await app.StartAsync(cancellationToken);
        string address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        return new LaunchedSandboxd(address.TrimEnd('/'), "in-process", async () =>
        {
            await app.StopAsync();
            await app.DisposeAsync();
        });
    }
}
