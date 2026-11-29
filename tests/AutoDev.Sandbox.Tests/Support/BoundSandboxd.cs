using System.Security.Cryptography;
using AutoDev.Contracts.Security;
using AutoDev.Sandbox.Controller.Provisioning;
using AutoDev.Sandbox.Protocol;
using Grpc.Net.Client;

namespace AutoDev.Sandbox.Tests.Support;

/// <summary>
/// A real <c>sandboxd</c> host in process, bound the way the controller binds it (mode, writable globs and the PHI-fixture
/// deny-list) and materialized from a bundle of <paramref name="repo"/>, with a runner-side client holding the run token.
/// </summary>
public sealed class BoundSandboxd : IAsyncDisposable
{
    private const string RunId = "ar_01JC4V2D8F0H2K4M6P8R0T2V4X";
    private readonly LaunchedSandboxd _launched;
    private readonly GrpcChannel _channel;
    private readonly string _sandboxId;
    private readonly string _token;

    private BoundSandboxd(LaunchedSandboxd launched, string sandboxId, string token)
    {
        _launched = launched;
        _sandboxId = sandboxId;
        _token = token;
        _channel = GrpcChannel.ForAddress(launched.Endpoint);
        Client = new Sandboxd.SandboxdClient(_channel);
    }

    /// <summary>The runner's client.</summary>
    public Sandboxd.SandboxdClient Client { get; }

    /// <summary>The call context of every tool call.</summary>
    public CallContext Context() => new() { SandboxId = _sandboxId, AgentRunId = RunId, Attempt = 1, RunToken = _token };

    /// <summary>Starts, binds and materializes a sandbox under <paramref name="temp"/>.</summary>
    public static async Task<BoundSandboxd> StartAsync(TempDirectory temp, GitRepoFixture repo, WorkspaceMode mode, IEnumerable<string> deniedReadGlobs,
        CancellationToken cancellationToken)
    {
        string sandboxId = "sbx-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6));
        string folder = temp.Sub(sandboxId);
        var spec = new LocalSandboxdSpec(sandboxId, Path.Join(folder, "workspace"), Path.Join(folder, "inbox"), Path.Join(folder, "scratch"));
        Directory.CreateDirectory(spec.WorkspaceRoot);
        Directory.CreateDirectory(spec.InboxRoot);
        Directory.CreateDirectory(spec.ScratchRoot);
        LaunchedSandboxd launched = await new InProcessSandboxdLauncher().StartAsync(spec, cancellationToken);
        string token = SandboxRunTokens.Derive(RandomNumberGenerator.GetBytes(32), sandboxId, RunId, 1);
        var sandbox = new BoundSandboxd(launched, sandboxId, token);

        var bind = new BindRequest
        {
            Context = new CallContext { SandboxId = sandboxId, AgentRunId = RunId, Attempt = 1 },
            RunTokenSha256 = SandboxRunTokens.Hash(token),
            Mode = mode,
        };
        if (mode == WorkspaceMode.Writable) bind.WritableGlobs.Add("**");
        if (mode == WorkspaceMode.TestsOverlay) bind.WritableGlobs.Add("tests/**");
        bind.DeniedReadGlobs.AddRange(deniedReadGlobs);
        await sandbox.Client.BindAsync(bind, cancellationToken: cancellationToken);

        string bundle = repo.Bundle(spec.InboxRoot);
        string sha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Join(spec.InboxRoot, bundle))));
        await sandbox.Client.MaterializeAsync(new MaterializeRequest { Context = sandbox.Context(), BundleRef = bundle, BundleSha256 = sha256, BaseSha = repo.Sha },
            cancellationToken: cancellationToken);
        return sandbox;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        _channel.Dispose();
        await _launched.DisposeAsync();
    }
}
