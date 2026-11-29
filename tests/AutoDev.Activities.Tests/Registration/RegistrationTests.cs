using AutoDev.Activities.FinOps;
using AutoDev.Activities.GitHubWriter;
using AutoDev.Activities.Integrations;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Catalog;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Temporalio.Client;

namespace AutoDev.Activities.Tests.Registration;

/// <summary>DI wiring in Local mode resolves every activity interface G2 owns, and Production fails fast without settings.</summary>
public sealed class RegistrationTests
{
    private static IConfiguration Config(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value))).Build();

    private static readonly (string, string)[] Local =
    [
        ("AutoDev:Mode", "Local"), ("AutoDev:Chat:PortalBaseUrl", "https://autodev.ssi.test/"), ("AutoDev:Chat:OpsChannel", "C0OPS"),
        ("AutoDev:GitHubWriter:BotOrg", "ssi-autodev"), ("AutoDev:GitHubWriter:Tenant", "ssi-core"),
    ];

    [Fact]
    public void LocalModeResolvesEveryActivityInterface()
    {
        IConfiguration config = Config(Local);
        var services = new ServiceCollection().AddLogging();
        services.AddSingleton(Substitute.For<ITemporalClient>());
        services.AddAutoDevIntegrations(config).AddAutoDevGitHubWriter(config).AddAutoDevFinOps(config);
        using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        using IServiceScope scope = provider.CreateScope();

        Type[] owned = [.. IntegrationsServiceCollectionExtensions.ActivityInterfaces, typeof(IGitHubActivities), typeof(IFinOpsActivities)];
        foreach (Type type in owned) Assert.NotNull(scope.ServiceProvider.GetRequiredService(type));
        Assert.All(owned, t => Assert.Equal(ImplementingGroups.Integrations, ((ActivityInterfaceAttribute)Attribute.GetCustomAttribute(t, typeof(ActivityInterfaceAttribute))!).ImplementedBy));
    }

    [Fact]
    public void ProductionFailsFastWithoutSettings()
    {
        IConfiguration config = Config(("AutoDev:Mode", "Production"), ("AutoDev:Data:ConnectionString", "Host=db.invalid"), ("AutoDev:Data:UseEntraAuth", "true"));
        var services = new ServiceCollection().AddLogging();
        services.AddAutoDevIntegrations(config);
        using ServiceProvider provider = services.BuildServiceProvider();
        Assert.ThrowsAny<Exception>(() => provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<AutoDev.Activities.Integrations.Control.ControlOptions>>().Value);
    }
}
