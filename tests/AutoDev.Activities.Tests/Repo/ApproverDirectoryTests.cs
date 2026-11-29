using System.Net;
using AutoDev.Activities.Integrations;
using AutoDev.Activities.Integrations.Approvers;
using AutoDev.Activities.Integrations.GitHub;
using AutoDev.Activities.Tests.TestKit;
using AutoDev.Contracts;
using AutoDev.Contracts.Model;
using AutoDev.Policy;
using AutoDev.Policy.Directory;
using Azure.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AutoDev.Activities.Tests.Repo;

/// <summary>
/// The Production directory seams of Policy (spec Sections 8.1, 8.4 and 8.5): CODEOWNERS through the read-only reader,
/// and group members, team roles and handles through Microsoft Graph REST and the principal directory.
/// </summary>
public sealed class ApproverDirectoryTests
{
    private static readonly RepoId Repo = new("ssi", "timekeeping-api");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly FakeGitHubReader _github = new();
    private readonly StubHttpHandler _graph = new();

    private sealed class FakeCredential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) => new("fake-graph-token", DateTimeOffset.MaxValue);
        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) => new(GetToken(requestContext, cancellationToken));
    }

    private GraphRoleDirectory Directory() => new(new HttpClient(_graph), new FakeCredential(), _github, new TestDirectory(),
        Options.Create(new RoleDirectoryOptions { TeamRoleGroups = { ["EngineeringManager"] = "grp-autodev-em-{team}", ["TechLead"] = "grp-autodev-tl-{team}" } }));

    private const string Page2 = "https://graph.microsoft.com/v1.0/groups/g-app/transitiveMembers/microsoft.graph.user?$skiptoken=2";

    private void Group(string name, string id, string members) => _graph
        .On(HttpMethod.Get, $"groups?$filter=displayName%20eq%20%27{name}%27", HttpStatusCode.OK, $$"""{"value":[{"id":"{{id}}"}]}""")
        .On(HttpMethod.Get, $"groups/{id}/transitiveMembers", HttpStatusCode.OK, members);

    [Fact]
    public async Task CodeOwnersComeFromTheReaderAtTheSha()
    {
        _github.CodeOwners = "*  @ssi/tk-owners\n/src/Payroll/ @payroll\n";
        CodeOwnersFile file = await new GitHubCodeOwnersSource(_github).GetAsync(Repo, "7c1e9a4", Ct);
        Assert.Equal(["@payroll"], file.OwnersOf("src/Payroll/Run.cs"));

        _github.CodeOwners = null;
        Assert.Empty((await new GitHubCodeOwnersSource(_github).GetAsync(Repo, null, Ct)).OwnersOf("src/Payroll/Run.cs"));
    }

    [Fact]
    public async Task GroupMembersArePagedAndExcludeGuestsAndDisabledAccounts()
    {
        _graph.On(HttpMethod.Get, "skiptoken=2", HttpStatusCode.OK, """{"value":[{"id":"oid-3","accountEnabled":true,"userType":"Member"}]}""");
        Group("grp-autodev-approvers-timekeeping", "g-app", $$"""
            {"value":[{"id":"oid-1","accountEnabled":true,"userType":"Member"},{"id":"oid-guest","accountEnabled":true,"userType":"Guest"},
            {"id":"oid-off","accountEnabled":false,"userType":"Member"}],"@odata.nextLink":"{{Page2}}"}
            """);

        IReadOnlySet<string> members = await Directory().GetGroupMembersAsync("grp-autodev-approvers-timekeeping", Ct);

        Assert.Equal(["oid-1", "oid-3"], members.Order());
        Assert.All(_graph.Requests, r => Assert.Equal("graph.microsoft.com", r.Uri.Host));
    }

    [Fact]
    public async Task AnUnknownOrAmbiguousGroupHasNoMembers()
    {
        _graph.On(HttpMethod.Get, "groups?$filter", HttpStatusCode.OK, """{"value":[{"id":"a"},{"id":"b"}]}""");
        Assert.Empty(await Directory().GetGroupMembersAsync("grp-autodev-approvers-timekeeping", Ct));
    }

    [Fact]
    public async Task APagingLinkToAnotherHostIsRefused()
    {
        Group("grp-autodev-approvers-timekeeping", "g-app", """{"value":[],"@odata.nextLink":"https://evil.example/steal"}""");
        await Assert.ThrowsAsync<InvalidOperationException>(() => Directory().GetGroupMembersAsync("grp-autodev-approvers-timekeeping", Ct));
    }

    [Fact]
    public async Task TeamRolesComeFromTheConfiguredRoleGroups()
    {
        Group("grp-autodev-em-timekeeping", "g-em", """{"value":[{"id":"oid-em"}]}""");
        Group("grp-autodev-tl-timekeeping", "g-tl", """{"value":[{"id":"oid-tl"},{"id":"oid-em"}]}""");

        IReadOnlyDictionary<string, IReadOnlyList<ActorRole>> roles = await Directory().GetTeamRolesAsync("timekeeping", Ct);

        Assert.Equal([ActorRole.EngineeringManager, ActorRole.TechLead], roles["oid-em"]);
        Assert.Equal([ActorRole.TechLead], roles["oid-tl"]);
    }

    [Fact]
    public async Task HandlesResolveThroughTeamMembershipAndThePrincipalDirectory()
    {
        _github.TeamMembers.Add("ssi/tk-owners:mchen");
        _github.TeamMembers.Add("ssi/tk-owners:unmapped-login");

        IReadOnlySet<string> oids = await Directory().ResolveHandlesAsync(["@ssi/tk-owners", "@palvarez", "@nobody", "someone@example.test"], Ct);

        Assert.Equal(["oid-mchen", "oid-palvarez"], oids.Order());
        Assert.Empty(_graph.Requests);
    }

    private static IConfiguration ProductionConfig() => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["AutoDev:Mode"] = "Production",
        ["AutoDev:Data:ConnectionString"] = "Host=db.invalid",
        ["AutoDev:Data:UseEntraAuth"] = "true",
        ["AutoDev:Directory:TeamRoleGroups:EngineeringManager"] = "grp-autodev-em-{team}",
    }).Build();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ProductionReplacesPolicysThrowingDefaultsInEitherOrder(bool policyFirst)
    {
        IConfiguration config = ProductionConfig();
        var services = new ServiceCollection().AddLogging();
        services.AddSingleton<IGitHubReader>(_github);
        services.AddSingleton<TokenCredential>(new FakeCredential());
        if (policyFirst) services.AddAutoDevPolicy(config);
        services.AddAutoDevIntegrations(config);
        if (!policyFirst) services.AddAutoDevPolicy(config);
        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.Single(services, d => d.ServiceType == typeof(ICodeOwnersSource));
        Assert.Single(services, d => d.ServiceType == typeof(IRoleDirectory));
        Assert.IsType<GitHubCodeOwnersSource>(provider.GetRequiredService<ICodeOwnersSource>());
        Assert.IsType<GraphRoleDirectory>(provider.GetRequiredService<IRoleDirectory>());
    }

    [Fact]
    public void ProductionNeedsTheTeamRoleGroups()
    {
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AutoDev:Mode"] = "Production", ["AutoDev:Data:ConnectionString"] = "Host=db.invalid", ["AutoDev:Data:UseEntraAuth"] = "true",
        }).Build();
        using ServiceProvider provider = new ServiceCollection().AddLogging().AddAutoDevIntegrations(config).BuildServiceProvider();
        Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<RoleDirectoryOptions>>().Value);
    }

    [Theory]
    [InlineData("NotARole", "grp-{team}")]
    [InlineData("TechLead", "grp-autodev-tl")]
    public void RoleGroupsMustNameARoleAndTheTeam(string role, string group) =>
        Assert.False(new RoleDirectoryOptions { TeamRoleGroups = { [role] = group } }.IsValid());
}
