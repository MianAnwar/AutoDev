using System.Security.Cryptography;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Temporal;
using AutoDev.Data;
using AutoDev.Sandbox.Controller;
using AutoDev.Sandbox.Controller.Repos;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Temporalio.Worker;

namespace AutoDev.Sandbox.Tests.Controller;

/// <summary>DI and Temporal registration by interface type (F-NOTES), mode selection and fail-fast Production settings.</summary>
public sealed class RegistrationTests
{
    [Fact]
    public void LocalRegistrationResolvesBothActivityInterfaces()
    {
        using ServiceProvider provider = Build(new()
        {
            ["AutoDev:Mode"] = "Local",
            ["AutoDev:Sandbox:Provisioner"] = "Fake",
            ["AutoDev:Sandbox:RunTokenKey"] = Convert.ToBase64String(new byte[32]),
            ["AutoDev:Sandbox:ReaperEnabled"] = "false",
        });
        using IServiceScope scope = provider.CreateScope();
        ISandboxActivities sandbox = scope.ServiceProvider.GetRequiredService<ISandboxActivities>();
        IVerifyActivities verify = scope.ServiceProvider.GetRequiredService<IVerifyActivities>();

        // Temporal reads the [Activity] attributes from the interfaces, not the classes.
        Assert.Equal(6, new TemporalWorkerOptions(TaskQueues.Sandbox).AddAllActivities(typeof(ISandboxActivities), sandbox).Activities.Count);
        Assert.Equal(2, new TemporalWorkerOptions(TaskQueues.Verify).AddAllActivities(typeof(IVerifyActivities), verify).Activities.Count);
    }

    [Fact]
    public void ProductionWithoutSettingsFailsAtStart()
    {
        using ServiceProvider provider = Build(new()
        {
            ["AutoDev:Mode"] = "Production",
            ["AutoDev:Data:ConnectionString"] = "Host=localhost",
            ["AutoDev:Data:UseEntraAuth"] = "true",
            ["AutoDev:Artifacts:Accounts:ssi-core"] = "https://example.blob.core.windows.net",
        });
        var error = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<SandboxOptions>>().Value);
        Assert.Contains(error.Failures, f => f.Contains("digest", StringComparison.Ordinal));
        Assert.Contains(error.Failures, f => f.Contains("RunTokenKeyVaultUri", StringComparison.Ordinal));
    }

    [Fact]
    public void TheGitHubRepoSourceUsesTheScopedReadRemote()
    {
        using RSA key = RSA.Create(2048);
        using ServiceProvider provider = Build(new()
        {
            ["AutoDev:Mode"] = "Local",
            ["AutoDev:Sandbox:Provisioner"] = "Fake",
            ["AutoDev:Sandbox:RepoSource"] = "GitHub",
            ["AutoDev:Sandbox:GitHubProxy"] = "http://autodev-egress-proxy.test:3128",
            ["AutoDev:Sandbox:GitHubApp:ClientId"] = "Iv1.test-writer",
            ["AutoDev:Sandbox:GitHubApp:PrivateKeyPem"] = key.ExportPkcs8PrivateKeyPem(),
            ["AutoDev:Sandbox:GitHubApp:Installations:ssi"] = "7",
            ["AutoDev:Sandbox:RunTokenKey"] = Convert.ToBase64String(new byte[32]),
            ["AutoDev:Sandbox:ReaperEnabled"] = "false",
        });
        Assert.IsType<GitHubRepoRemote>(provider.GetRequiredService<IRepoRemote>());
    }

    [Fact]
    public void TheGitHubRepoSourceWithoutItsAppFailsAtStart()
    {
        using ServiceProvider provider = Build(new()
        {
            ["AutoDev:Mode"] = "Local",
            ["AutoDev:Sandbox:Provisioner"] = "Fake",
            ["AutoDev:Sandbox:RepoSource"] = "GitHub",
            ["AutoDev:Sandbox:GitHubProxy"] = "http://autodev-egress-proxy.test:3128",
        });
        var error = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<SandboxOptions>>().Value);
        Assert.Contains(error.Failures, f => f.Contains("GitHubApp", StringComparison.Ordinal));
    }

    [Fact]
    public void TheDenyListNeedsThePolicyBundleAndSharesAHostsPolicySource()
    {
        Dictionary<string, string?> local = new()
        {
            ["AutoDev:Mode"] = "Local",
            ["AutoDev:Sandbox:Provisioner"] = "Fake",
            ["AutoDev:Sandbox:RunTokenKey"] = Convert.ToBase64String(new byte[32]),
            ["AutoDev:Sandbox:ReaperEnabled"] = "false",
        };
        using ServiceProvider missing = Build(local);
        var error = Assert.Throws<OptionsValidationException>(() => missing.GetRequiredService<IOptions<AutoDev.Policy.PolicyOptions>>().Value);
        Assert.Contains(error.Failures, f => f.Contains("PolicyPath", StringComparison.Ordinal));

        local["AutoDev:Policy:PolicyPath"] = AutoDev.Sandbox.Tests.Support.SamplePolicy.Directory;
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection(local).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAutoDevData(config);
        AutoDev.Policy.PolicyServiceCollectionExtensions.AddAutoDevPolicy(services, config);
        services.AddAutoDevSandbox(config);
        Assert.Single(services, d => d.ServiceType == typeof(AutoDev.Policy.IPolicySource));
        using ServiceProvider provider = services.BuildServiceProvider();
        Assert.Contains("**/fixtures/phi/**", provider.GetRequiredService<AutoDev.Policy.IPolicySource>().Current.Tools.PhiFixtureDenyList);
    }

    [Fact]
    public void ProductionNeverRunsLocalSandboxes() =>
        Assert.Throws<InvalidOperationException>(() => Build(new() { ["AutoDev:Mode"] = "Production", ["AutoDev:Sandbox:Provisioner"] = "Local" }));

    [Fact]
    public void LeasesAreFarBelowThePayloadLimit()
    {
        var lease = new SandboxLease("sbx-0123456789ab", "https://10.1.2.3:8443", SandboxMode.Writable, "ar_01JC4V2D8F0H2K4M6P8R0T2V4X", 3,
            DateTimeOffset.UnixEpoch, "autodev.azurecr.io/sandboxd@sha256:" + new string('a', 64));
        PayloadGuard.EnsureWithinLimit(lease);
        PayloadGuard.EnsureWithinLimit(new ChangesetExtraction(new ArtifactRef("art_1", new string('b', 64), "impl.changeset"), 40, 400));
    }

    private static ServiceProvider Build(Dictionary<string, string?> settings)
    {
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAutoDevData(config);
        services.AddAutoDevSandbox(config);
        return services.BuildServiceProvider();
    }
}
