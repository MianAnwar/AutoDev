using System.Text;
using System.Text.Json;
using AutoDev.Agents.Tests.Support;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Policy;
using AutoDev.Policy.Activities;
using AutoDev.Policy.Directory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Temporalio.Extensions.Hosting;

namespace AutoDev.Agents.Tests.Policy;

/// <summary>
/// <see cref="PolicyActivities"/> over the sample policy: the fork owner on routing decisions (spec Section 8.6), the
/// approved option's <c>contractChanges</c> in changeset risk (Section 5.3), and the Production directory seams that
/// Integrations supplies (Sections 8.4 and 8.5).
/// </summary>
public sealed class PolicyActivitiesTests
{
    private const string Errors = "src/Timekeeping.Api/Errors/ErrorCodes.cs";
    private const string Listed = "A malformed line returns TKS-400-CORRECTION-PARSE instead of TKS-400-FIELD-COUNT";
    private readonly TestWorld _world = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private PolicyActivities Activities(IPolicySource? policy = null)
    {
        LocalDirectory directory = LocalDirectory.Load(TestPaths.LocalDirectory);
        return new(policy ?? _world.PolicySource, _world.Artifacts, directory, directory, Substitute.For<ITrustedKeyProvider>(), _world.Time,
            NullLogger<PolicyActivities>.Instance);
    }

    private async Task<RoutingDecision> RouteAsync(string repo)
    {
        ArtifactRef brief = await _world.PutAsync(ArtifactTypes.IntakeCaseBrief,
            JsonSerializer.Serialize(new { repo, lob = new[] { "ALPHA" }, kind = "Bug", summary = "Shift rounding is off by a quarter hour" }));
        var channel = new ChannelRef(ChatPlatform.Slack, "T0SSI", "C0TIMEKEEPING", "1764000000.000100");
        return await Activities().EvaluateRoutingPolicyAsync(new RoutingPolicyRequest(TestWorld.Scope(PhaseKind.Intake), brief, channel));
    }

    private Task<ArtifactRef> PlanAsync(params string[] contractChanges) => _world.PutAsync(ArtifactTypes.PlanOptions, JsonSerializer.Serialize(new
    {
        recommended = "A",
        options = new[] { new { id = "A", scopePaths = new[] { Errors }, newFiles = Array.Empty<string>(), contractChanges, estimatedLines = 2, newDependencies = Array.Empty<string>() } },
    }), TestWorld.Scope(PhaseKind.Plan));

    private async Task<RiskDecision> ChangesetRiskAsync(ArtifactRef? approvedOption)
    {
        string diff = $"diff --git a/{Errors} b/{Errors}\nindex 1111111..2222222 100644\n--- a/{Errors}\n+++ b/{Errors}\n@@ -1,1 +1,1 @@\n" +
            "-    public const string FieldCount = \"TKS-400-FIELD-COUNT\";\n+    public const string CorrectionParse = \"TKS-400-CORRECTION-PARSE\";\n";
        ArtifactRef changeset = await _world.PutAsync(ArtifactTypes.ImplChangeset, diff, TestWorld.Scope(PhaseKind.Implement));
        var request = new RiskPolicyRequest(TestWorld.Scope(PhaseKind.Verify), RiskSubject.Changeset, changeset, TestWorld.Pin, CaseKind.Bug, "A",
            ApprovedTier: RiskTier.Medium, ApprovedScope: [Errors], EstimatedLines: 2, ApprovedOptionRef: approvedOption);
        return await Activities().EvaluateRiskPolicyAsync(request);
    }

    private async Task<string> BodyAsync(ArtifactRef artifact) => Encoding.UTF8.GetString(await _world.Artifacts.GetContentAsync(artifact, Ct));

    [Fact]
    public async Task RoutingNamesTheBotOrganizationThatOwnsTheFork()
    {
        RoutingDecision decision = await RouteAsync("ssi/timekeeping-api");

        Assert.True(decision.InScope);
        Assert.Equal("ssi-autodev", decision.ForkOwner);
        Assert.Contains("\"forkOwner\":\"ssi-autodev\"", await BodyAsync(decision.Ref), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnOutOfScopeRepoHasNoForkOwner()
    {
        RoutingDecision decision = await RouteAsync("ssi/locums-scheduler");

        Assert.False(decision.InScope);
        Assert.Null(decision.ForkOwner);
    }

    [Theory]
    [InlineData("forkOwner: ssi-autodev", "forkOwner: ssi")]        // the target repo's own organization
    [InlineData("forkOwner: ssi-autodev", "forkOwner: \"bad/owner\"")]   // not an organization name
    public void AForkOwnerOutsideABotOrganizationFailsTheLoad(string from, string to)
    {
        var files = Directory.EnumerateFiles(TestPaths.PolicyDir, "*.yaml", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(TestPaths.PolicyDir, f).Replace('\\', '/'), File.ReadAllText);
        Assert.Contains(from, files["routing.yaml"], StringComparison.Ordinal);
        files["routing.yaml"] = files["routing.yaml"].Replace(from, to, StringComparison.Ordinal);

        Assert.Throws<InvalidDataException>(() => PolicyLoader.Load(files));
    }

    [Fact]
    public async Task AContractChangeTheApprovedOptionListsStaysAtTheApprovedTier()
    {
        RiskDecision risk = await ChangesetRiskAsync(await PlanAsync(Listed));

        Assert.Equal(RiskTier.Medium, risk.Tier);
        Assert.False(risk.UnlistedContractChange);
        Assert.False(risk.IsScopeViolation());
    }

    [Fact]
    public async Task AContractChangeTheApprovedOptionDoesNotListIsAScopeViolation()
    {
        RiskDecision risk = await ChangesetRiskAsync(await PlanAsync());

        Assert.True(risk.UnlistedContractChange);
        Assert.True(risk.IsScopeViolation());
        Assert.Contains("\"unlistedContractChange\":true", await BodyAsync(risk.Ref), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutTheApprovedOptionAnyContractEditIsHigh()
    {
        RiskDecision risk = await ChangesetRiskAsync(approvedOption: null);

        Assert.Equal(RiskTier.High, risk.Tier);
        Assert.False(risk.UnlistedContractChange);
    }

    [Fact]
    public async Task APlanListingABreakingContractChangeIsHigh()
    {
        var request = new RiskPolicyRequest(TestWorld.Scope(PhaseKind.Plan), RiskSubject.Plan, await PlanAsync("Breaking: drops TKS-400-FIELD-COUNT"),
            TestWorld.Pin, CaseKind.Bug);

        Assert.Equal(RiskTier.High, (await Activities().EvaluateRiskPolicyAsync(request)).Tier);
    }

    private static Dictionary<string, string> PolicyFiles() => Directory.EnumerateFiles(TestPaths.PolicyDir, "*.yaml", SearchOption.AllDirectories)
        .ToDictionary(f => Path.GetRelativePath(TestPaths.PolicyDir, f).Replace('\\', '/'), File.ReadAllText);

    private static GateSpecRequest GateRequest(GateKind kind, RiskTier? tier, ArtifactRef subject) => new()
    {
        GateId = $"case/{TestWorld.CaseId}/gate/1",
        CaseId = TestWorld.CaseId,
        Tenant = TestWorld.Tenant,
        Kind = kind,
        Nonce = "nonce-1",
        Channel = new ChannelRef(ChatPlatform.Slack, "T0SSI", "C0TIMEKEEPING", "1764000000.000100"),
        RequesterOid = "00000000-0000-0000-0000-0000000000c1",
        CaseOwnerOid = "00000000-0000-0000-0000-0000000000c2",
        OpenedAt = new DateTimeOffset(2026, 11, 24, 15, 0, 0, TimeSpan.Zero),
        AllowedDecisions = [DecisionKind.Approve, DecisionKind.Reject],
        Risk = tier is { } t ? new RiskDecision { Ref = subject, Tier = t, PolicyVersion = "test", PolicyDecisionId = "test" } : null,
        Repo = TestWorld.Pin.Repo,
        ScopePaths = [Errors],
        CaseKind = CaseKind.Bug,
    };

    [Fact]
    public async Task AGateSnapshotsTheScopeCodeownersTheTeamManagersAndThePolicyStepUpContext()
    {
        ArtifactRef plan = await PlanAsync();
        Dictionary<string, string> files = PolicyFiles();
        files["approvals.yaml"] = files["approvals.yaml"].Replace("stepUpAuthContext: c1", "stepUpAuthContext: c7", StringComparison.Ordinal);
        IPolicySource policy = Substitute.For<IPolicySource>();
        policy.Current.Returns(PolicyLoader.Load(files));

        GateSpec high = await Activities(policy).SnapshotGateSpecAsync(GateRequest(GateKind.PlanApproval, RiskTier.High, plan));
        Assert.True(high.RequiresStepUp);
        Assert.Equal("c7", high.RequiredAuthContext);
        // Every CODEOWNER of the scope (@tk-owners) and the team's EM, whoever the gate's roles admit.
        Assert.Equal(["00000000-0000-0000-0000-0000000000a1", "00000000-0000-0000-0000-0000000000a2"], high.CodeownerOids);
        Assert.Equal(["00000000-0000-0000-0000-0000000000e1"], high.EngineeringManagerOids);

        GateSpec medium = await Activities().SnapshotGateSpecAsync(GateRequest(GateKind.PlanApproval, RiskTier.Medium, plan));
        Assert.Null(medium.RequiredAuthContext);
        Assert.Equal(["00000000-0000-0000-0000-0000000000e1"], medium.EngineeringManagerOids);
        Assert.DoesNotContain("00000000-0000-0000-0000-0000000000e1", medium.Eligible.Keys);

        // An escalation admits only the EM and the case owner, but still names the scope's CODEOWNERS for Reassign.
        GateSpec escalation = await Activities().SnapshotGateSpecAsync(GateRequest(GateKind.Escalation, null, plan));
        Assert.Equal(["00000000-0000-0000-0000-0000000000a1", "00000000-0000-0000-0000-0000000000a2"], escalation.CodeownerOids);
        Assert.DoesNotContain("00000000-0000-0000-0000-0000000000a1", escalation.Eligible.Keys);
    }

    [Fact]
    public void ABlankStepUpContextFailsTheLoad()
    {
        Dictionary<string, string> files = PolicyFiles();
        files["approvals.yaml"] = files["approvals.yaml"].Replace("stepUpAuthContext: c1", "stepUpAuthContext: \"\"", StringComparison.Ordinal);

        Assert.Throws<InvalidDataException>(() => PolicyLoader.Load(files));
    }

    private static IConfiguration Production() => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["AutoDev:Mode"] = "Production",
        ["AutoDev:Policy:PolicyPath"] = TestPaths.PolicyDir,
    }).Build();

    // A Production host that runs the policy activities, as Hosts.Workers wires it.
    private static IServiceCollection PolicyWorker(IServiceCollection services)
    {
        new TemporalWorkerServiceOptionsBuilder("autodev.integrations", services).AddAutoDevPolicyActivities();
        return services;
    }

    [Fact]
    public void ProductionTakesTheDirectorySeamsFromIntegrationsInEitherOrder()
    {
        ICodeOwnersSource codeOwners = Substitute.For<ICodeOwnersSource>();
        IRoleDirectory roles = Substitute.For<IRoleDirectory>();
        var integrationsFirst = new ServiceCollection();
        integrationsFirst.TryAddSingleton(codeOwners);
        integrationsFirst.TryAddSingleton(roles);
        PolicyWorker(integrationsFirst.AddAutoDevPolicy(Production()));
        IServiceCollection policyFirst = PolicyWorker(new ServiceCollection().AddAutoDevPolicy(Production()));
        policyFirst.TryAddSingleton(codeOwners);
        policyFirst.TryAddSingleton(roles);

        foreach (IServiceCollection services in new[] { integrationsFirst, policyFirst })
        {
            using ServiceProvider provider = services.BuildServiceProvider();
            Assert.Equal(TestPaths.PolicyDir, provider.GetRequiredService<IOptions<PolicyOptions>>().Value.PolicyPath);
            Assert.Same(codeOwners, provider.GetRequiredService<ICodeOwnersSource>());
            Assert.Same(roles, provider.GetRequiredService<IRoleDirectory>());
        }
    }

    [Fact]
    public void AProductionPolicyWorkerWithoutTheDirectorySeamsFailsOnStart()
    {
        using ServiceProvider provider = PolicyWorker(new ServiceCollection().AddAutoDevPolicy(Production())).BuildServiceProvider();

        var failure = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<PolicyOptions>>().Value);
        Assert.Contains("ICodeOwnersSource and IRoleDirectory", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AProductionHostThatOnlyEvaluatesPolicyNeedsNoDirectory()
    {
        using ServiceProvider provider = new ServiceCollection().AddAutoDevPolicy(Production()).BuildServiceProvider();

        Assert.Equal(TestPaths.PolicyDir, provider.GetRequiredService<IOptions<PolicyOptions>>().Value.PolicyPath);
        Assert.NotNull(provider.GetRequiredService<IPolicySource>());
    }
}
