extern alias sandboxd;

using AutoDev.Sandbox.Controller.Provisioning;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using sandboxd::AutoDev.Sandbox.Daemon;

namespace AutoDev.Integration.Tests.Support;

/// <summary>
/// The Local provisioner's launcher for this suite: the real <c>sandboxd</c> host in the test process (Local mode, plain
/// HTTP/2 on a free loopback port) instead of a child process, with <c>dotnet</c> mapped to <see cref="FakeToolchain"/>. The
/// controller still uploads the bundle, binds, materializes and locks egress through the gRPC contract, and the agents call
/// it over gRPC.
/// </summary>
internal sealed class InProcessSandboxd(string dotnet) : ISandboxdLauncher
{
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
            ["AutoDev:Sandboxd:ToolPaths:dotnet"] = dotnet,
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
