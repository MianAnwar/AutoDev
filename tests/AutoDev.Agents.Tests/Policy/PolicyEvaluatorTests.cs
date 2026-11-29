using AutoDev.Agents.Tests.Support;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Policy;
using AutoDev.Policy.Evaluation;
using AutoDev.Policy.Paths;

namespace AutoDev.Agents.Tests.Policy;

/// <summary>Routing, autonomy, risk tiers and approvals over the sample <c>autodev-policy</c> (spec Sections 8.3 and 8.4).</summary>
public sealed class PolicyEvaluatorTests
{
    private static readonly PolicyEvaluator Evaluator = new(TestWorld.Policy);
    private static readonly DateTimeOffset Now = new(2026, 11, 24, 15, 0, 0, TimeSpan.Zero);
    private const string Repo = "ssi/timekeeping-api";

    private static RouteOutcome Route(string? repo, string[] lobs, CaseKind kind = CaseKind.Bug, string? summary = null, bool synthetic = false) =>
        Evaluator.Route(new RouteInput(TestWorld.Tenant, repo, null, lobs, kind, false, summary, false, synthetic), Now).Value;

    [Fact]
    public void AnOnboardedRepoIsInScopeAtL2WithCatalogOwners()
    {
        RouteOutcome route = Route(Repo, ["ALPHA"]);
        Assert.True(route.InScope);
        Assert.Equal(AutonomyLevel.L2, route.Autonomy);
        Assert.Equal("timekeeping", route.Repo!.Team);
        Assert.Equal("main", route.Repo.BaseBranch);
        Assert.Null(route.ShadowChannel);
    }

    [Theory]
    [InlineData("ssi/timekeeping-api", "LEGACY", "divested_lob")]
    [InlineData("ssi/locums-scheduler", "ALPHA", "repo_not_allowlisted")]
    [InlineData("ssi/unknown", "ALPHA", "repo_not_in_catalog")]
    [InlineData("ssi/timekeeping-api", "XYZ", "lob_not_allowed")]
    public void DenyByDefault(string repo, string lob, string reason)
    {
        RouteOutcome route = Route(repo, [lob]);
        Assert.False(route.InScope);
        Assert.Equal(reason, route.OutOfScopeReason);
    }

    [Fact]
    public void QuestionsCloseEarly() => Assert.Equal("kind_not_supported", Route(Repo, ["ALPHA"], CaseKind.Question).OutOfScopeReason);

    [Fact]
    public void ANewRepoObservesInShadow()
    {
        RouteOutcome route = Route("ssi/credentialing-service", ["ALPHA"]);
        Assert.Equal(AutonomyLevel.L0, route.Autonomy);
        Assert.NotNull(route.ShadowChannel);
    }

    [Fact]
    public void SecurityKeywordsSetSecuritySensitiveAndRouteToAppSec()
    {
        RouteOutcome route = Route(Repo, ["ALPHA"], summary: "Possible auth bypass on the approvals endpoint");
        Assert.True(route.SecuritySensitive);
        Assert.Equal("C0APPSEC", route.AppSecChannel!.Channel);
    }

    [Fact]
    public void L3AppliesOnlyToPreapprovedClasses()
    {
        Assert.Equal(AutonomyLevel.L3, Evaluator.Autonomy(Repo, ChangeClass.TestsOnly, Now).Value);
        Assert.Equal(AutonomyLevel.L2, Evaluator.Autonomy(Repo, ChangeClass.General, Now).Value);
    }

    private static RiskOutcome Risk(string[] paths, int lines, CaseKind kind = CaseKind.Bug, bool injection = false, string repo = Repo) =>
        Evaluator.Risk(new RiskInput(repo, RiskSubject.Plan, kind, paths, lines) { InjectionFlagged = injection }).Value;

    [Fact]
    public void TestsOnlyIsLowAndTheRequesterMayApprove()
    {
        RiskOutcome risk = Risk(["tests/Timekeeping.Api.Tests/ShiftTests.cs"], 20);
        Assert.Equal(RiskTier.Low, risk.Tier);
        Assert.Equal(ChangeClass.TestsOnly, risk.Class);
        Assert.False(risk.Approvals.ExcludeRequester);
        Assert.Equal(25m, risk.CaseCapUsd);
        Assert.Equal(50, risk.DiffLineCap);
    }

    [Fact]
    public void ConsequentialLogicIsHighWithStepUpInThePortal()
    {
        RiskOutcome risk = Risk(["src/Timekeeping.Api/Payroll/PayCalculator.cs"], 30);
        Assert.Equal(RiskTier.High, risk.Tier);
        Assert.Equal(2, risk.Approvals.Quorum);
        Assert.True(risk.Approvals.StepUp);
        Assert.True(risk.Approvals.PortalOnly);
        Assert.True(risk.Approvals.ExcludeRequester);
        Assert.Contains(ActorRole.EngineeringManager, risk.Approvals.RequiredRoles());
    }

    [Fact]
    public void ProtectedPathsAreRestrictedAndProposalOnly()
    {
        RiskOutcome risk = Risk([".github/workflows/ci.yml", "src/Timekeeping.Api/Shifts/ShiftService.cs"], 10);
        Assert.Equal(RiskTier.Restricted, risk.Tier);
        Assert.Equal([".github/workflows/ci.yml"], risk.ProtectedPathHits);
        Assert.Equal(0, risk.Approvals.Quorum);
    }

    [Fact]
    public void SizeRaisesTheTier()
    {
        Assert.Equal(RiskTier.Medium, Risk(["tests/A.cs"], 60).Tier);
        Assert.Equal(RiskTier.High, Risk(["src/Timekeeping.Api/Shifts/ShiftService.cs"], 450).Tier);
    }

    [Fact]
    public void InjectionFlagsRaiseButNeverLower()
    {
        Assert.Equal(RiskTier.Medium, Risk(["tests/A.cs"], 10, injection: true).Tier);
        Assert.Equal(RiskTier.High, Risk(["src/Timekeeping.Api/Payroll/X.cs"], 10, injection: true).Tier);
    }

    [Fact]
    public void ARepoWithoutARiskMapIsRestricted() => Assert.Equal(RiskTier.Restricted, Risk(["src/A.cs"], 1, repo: "ssi/locums-scheduler").Tier);

    [Fact]
    public void AMediumFeatureNeedsProductOwnerAndTechLead()
    {
        RiskOutcome risk = Risk(["src/Timekeeping.Api/Shifts/ShiftService.cs"], 120, CaseKind.Feature);
        Assert.Equal(RiskTier.Medium, risk.Tier);
        Assert.Equal(2, risk.Approvals.Quorum);
        Assert.Equal([ActorRole.ProductOwner, ActorRole.TechLead], risk.Approvals.RequiredRoles());
    }

    [Fact]
    public void AChangesetIsComparedWithTheApprovedTierScopeAndLineCap()
    {
        var input = new RiskInput(Repo, RiskSubject.Changeset, CaseKind.Bug, ["src/Timekeeping.Api/Shifts/ShiftService.cs", "src/Timekeeping.Api/Other.cs"], 60)
        {
            ApprovedTier = RiskTier.Low,
            ApprovedScope = ["src/Timekeeping.Api/Shifts/ShiftService.cs"],
        };
        RiskOutcome risk = Evaluator.Risk(input).Value;
        Assert.Equal(["src/Timekeeping.Api/Other.cs"], risk.OutOfScopePaths);
        Assert.True(risk.ExceedsApprovedTier);
        Assert.True(risk.ExceedsLineCap);
    }

    [Fact]
    public void HighDiffCapIsTheEstimatePlusAQuarter() => Assert.Equal(125, Evaluator.DiffLineCap(RiskTier.High, 100));

    [Fact]
    public void EveryDecisionHasAReasonTrace()
    {
        var result = Evaluator.Risk(new RiskInput(Repo, RiskSubject.Plan, CaseKind.Bug, ["src/Timekeeping.Api/Shifts/ShiftService.cs"], 450));
        Assert.Contains(result.Trace, s => s.Rule == "risk.size.high");
        Assert.Contains(result.Trace, s => s.Rule == "risk.tier" && s.Outcome == "High");
    }

    [Fact]
    public void BudgetExtensionAboveTwiceTheTierCapNeedsTheEngineeringManager()
    {
        var facts = new GateFacts(GateKind.BudgetExtension, CaseKind.Bug, null, false, new BudgetRequestInfo(39m, 5m, 50m, 40m, 40m));
        ApprovalRequirement requirement = Evaluator.GateRequirement(facts).Value;
        Assert.Equal([ActorRole.EngineeringManager], requirement.RequiredRoles());
        Assert.True(requirement.ExcludeRequester);
    }

    [Fact]
    public void SecuritySensitivePlansAddASecuritySlotAndGoToThePortal()
    {
        var risk = new RiskDecision { Ref = new ArtifactRef("art_1", "00", "plan.risk"), Tier = RiskTier.Medium, PolicyVersion = "v", PolicyDecisionId = "pd" };
        ApprovalRequirement requirement = Evaluator.GateRequirement(new GateFacts(GateKind.PlanApproval, CaseKind.Bug, risk, true, null)).Value;
        Assert.Equal(2, requirement.Quorum);
        Assert.Contains(ActorRole.SecurityChampion, requirement.RequiredRoles());
        Assert.True(requirement.PortalOnly);
    }

    [Fact]
    public void TheLadderIsSnapshottedAsWallClockDeltasAndExpiryIsCappedAtSevenDays()
    {
        BusinessCalendar calendar = Evaluator.CalendarFor("timekeeping");
        ApprovalRequirement low = Evaluator.ApprovalsFor(RiskTier.Low, CaseKind.Bug, ChangeClass.General, new ReasonTrace());
        (IReadOnlyList<ReminderRung> ladder, TimeSpan expiry) = GateLadder.Build(calendar, Now, low.Ladder, low.ExpiryBusinessDays);
        Assert.Equal(TimeSpan.FromHours(4), ladder[0].Wait);            // Tuesday 10:00 local, thread ping at 14:00
        Assert.Equal(TimeSpan.FromHours(20), ladder[1].Wait);           // team channel Wednesday 10:00
        Assert.Equal(TimeSpan.FromHours(48), ladder[2].Wait);           // Thursday is a holiday: EM on Friday 10:00
        Assert.True(ladder[^1].IsExpiry);
        Assert.Equal(GateSpec.MaxLifetime, expiry);                     // 5 business days would pass the 7-day cap
    }

    [Theory]
    [InlineData("*.props", "src/Directory.Build.props", true)]
    [InlineData(".github/workflows/**", ".github/workflows/ci.yml", true)]
    [InlineData("/build.*", "build.ps1", true)]
    [InlineData("/build.*", "src/build.cs", false)]
    [InlineData("tests/**", "tests/a/b/C.cs", true)]
    [InlineData("**/*.Tests/**", "src/Timekeeping.Tests/A.cs", true)]
    [InlineData("src/*.cs", "src/a/B.cs", false)]
    public void GlobsFollowCodeOwnersSemantics(string pattern, string path, bool expected) => Assert.Equal(expected, Glob.IsMatch(pattern, path));

    [Theory]
    [InlineData("../etc/passwd")]
    [InlineData("/etc/passwd")]
    [InlineData(".git/config")]
    [InlineData("src\\a.cs")]
    [InlineData("C:/x")]
    public void UnsafePathsAreRejected(string path) => Assert.Null(RepoPaths.Normalize(path));

    [Fact]
    public void AnUnknownPolicyKeyFailsTheLoad()
    {
        var files = Directory.EnumerateFiles(TestPaths.PolicyDir, "*.yaml", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(TestPaths.PolicyDir, f).Replace('\\', '/'), File.ReadAllText);
        files["budgets.yaml"] += "\nunknownCap: 1\n";
        Assert.ThrowsAny<Exception>(() => PolicyLoader.Load(files));
    }
}
