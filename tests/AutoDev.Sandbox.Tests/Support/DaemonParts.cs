extern alias sandboxd;

using Microsoft.Extensions.Options;
using sandboxd::AutoDev.Sandbox.Daemon;
using sandboxd::AutoDev.Sandbox.Daemon.Git;
using sandboxd::AutoDev.Sandbox.Daemon.Workspace;

namespace AutoDev.Sandbox.Tests.Support;

/// <summary>The daemon's workspace components over temp folders, without the gRPC host.</summary>
public sealed class DaemonParts
{
    /// <summary>Creates the components under <paramref name="temp"/>.</summary>
    public DaemonParts(TempDirectory temp, string workspace = "workspace")
    {
        Options = new SandboxdOptions { WorkspaceRoot = temp.Sub(workspace), InboxRoot = temp.Sub(workspace + "-inbox"), ScratchRoot = temp.Sub(workspace + "-scratch") };
        IOptions<SandboxdOptions> options = Microsoft.Extensions.Options.Options.Create(Options);
        Guard = new PathGuard(Options.WorkspaceRoot);
        Files = new WorkspaceFiles(Guard);
        Git = new WorkspaceGit(new GitCli(options), Guard, options);
    }

    public SandboxdOptions Options { get; }

    public PathGuard Guard { get; }

    public WorkspaceFiles Files { get; }

    public WorkspaceGit Git { get; }

    /// <summary>A path inside the workspace.</summary>
    public string At(string relative) => Path.Join(Options.WorkspaceRoot, relative);
}
