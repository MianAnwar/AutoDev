using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using AutoDev.Data;
using AutoDev.Sandbox.Controller;
using AutoDev.Sandbox.Controller.Provisioning;
using AutoDev.Sandbox.Protocol;
using AutoDev.Sandbox.Tests.Support;
using Grpc.Net.Client;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AutoDev.Sandbox.Tests.EndToEnd;

/// <summary>
/// The controller loads the PHI-fixture deny-list from the policy bundle (<c>tool-policy.yaml</c>
/// <c>phiFixtureDenyList</c>, through <c>AutoDev:Policy:PolicyPath</c>) and sends it in every <c>Bind</c>, so the pod a
/// runner leases refuses fixture reads (spec Sections 5.3 and 9.1; finding HYG-1). Wired through
/// <c>AddAutoDevSandbox</c> exactly as the sandbox worker role wires it, with the real <c>sandboxd</c> host in process.
/// </summary>
public sealed class PhiFixtureControllerTests : IAsyncDisposable
{
    private const string RunId = "ar_01JC4V2D8F0H2K4M6P8R0T2V4X";
    private static readonly RepoId Repo = new("ssi", "sample-service");
    private static readonly byte[] Key = Enumerable.Range(40, 32).Select(i => (byte)i).ToArray();
    private readonly TempDirectory _temp = new();
    private readonly ArtifactScope _scope = new("ssi-core", "AD-2026-004311", new DateTimeOffset(2026, 11, 28, 9, 0, 0, TimeSpan.Zero), "10-investigate", "a1");

    public ValueTask DisposeAsync()
    {
        _temp.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task TheControllerSendsThePolicyDenyListAndTheLeasedPodEnforcesIt()
    {
        GitRepoFixture origin = PhiFixtures.Repo(_temp);
        await using ServiceProvider provider = Build(new()
        {
            ["AutoDev:Policy:PolicyPath"] = SamplePolicy.Directory,
            ["AutoDev:Sandbox:LocalRepos:" + Repo.FullName()] = origin.Path,
        });
        using IServiceScope scope = provider.CreateScope();
        ISandboxActivities activities = scope.ServiceProvider.GetRequiredService<ISandboxActivities>();

        RepoPin pin = await activities.PinRepoAsync(new PinRepoRequest(_scope, Repo, "main"));
        SandboxLease lease = await activities.AcquireSandboxAsync(new SandboxRequest(_scope, RunId, 1, SandboxMode.ReadOnly, pin));

        using GrpcChannel channel = GrpcChannel.ForAddress(lease.Endpoint);
        var client = new Sandboxd.SandboxdClient(channel);
        var context = new CallContext { SandboxId = lease.SandboxId, AgentRunId = RunId, Attempt = 1, RunToken = SandboxRunTokens.Derive(Key, lease.SandboxId, RunId, 1) };
        await PhiFixtures.AssertDenied(client.ReadFileAsync(new ReadFileRequest { Context = context, Path = "tests/fixtures/phi/x.json" }, cancellationToken: Ct).ResponseAsync);
        await PhiFixtures.AssertDenied(client.ReadFileAsync(new ReadFileRequest { Context = context, Path = "tests/App.Tests/TestData/Patients/p1.json" }, cancellationToken: Ct).ResponseAsync);
        Assert.Equal("# Sample", (await client.ReadFileAsync(new ReadFileRequest { Context = context, Path = "README.md" }, cancellationToken: Ct)).Content);

        await activities.ReleaseSandboxAsync(new SandboxReleaseRequest(_scope.Tenant, _scope.CaseId));
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ServiceProvider Build(Dictionary<string, string?> settings)
    {
        settings["AutoDev:Mode"] = "Local";
        settings["AutoDev:Sandbox:Provisioner"] = "Local";
        settings["AutoDev:Sandbox:LocalLauncher"] = "InProcess";
        settings["AutoDev:Sandbox:LocalRoot"] = _temp.Sub("sandboxes");
        settings["AutoDev:Sandbox:BundleCacheRoot"] = _temp.Sub("cache");
        settings["AutoDev:Sandbox:RunTokenKey"] = Convert.ToBase64String(Key);
        settings["AutoDev:Sandbox:ReaperEnabled"] = "false";
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<ISandboxdLauncher, InProcessSandboxdLauncher>();
        services.AddAutoDevData(config);
        services.AddAutoDevSandbox(config);
        return services.BuildServiceProvider();
    }
}
