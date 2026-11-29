using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Phases;
using AutoDev.Contracts.Security;
using AutoDev.Workflows.Cases;

namespace AutoDev.Workflows.Tests.Support;

/// <summary>Builds <see cref="CaseState"/> values by applying the happy path, so each test starts from a realistic state.</summary>
public static class States
{
    /// <summary>S1's start time (a Tuesday, inside business hours).</summary>
    public static readonly DateTimeOffset T0 = new(2026, 11, 3, 14, 18, 45, TimeSpan.Zero);
    public const string CaseId = "AD-2026-004211";

    public static CaseState Received(bool synthetic = false) => CaseState.From(TestData.Start(CaseId, T0, synthetic))
        .WithTrustedKeys(TrustedKeys.Empty)
        .WithControl(new ControlState([], "policy@2026.11.1", TestData.Ref(ArtifactTypes.CaseManifest, "config"), false, TenantBudgetState.Normal, false, T0));

    public static CaseState Triaging() => Received().Apply(new CaseCardPosted(new ChatMessageRef(ChatPlatform.Slack, "C07TKBUGS", "ts-1")), T0).WithActionsDone();

    public static IntakeOutcome Ready(CaseKind kind = CaseKind.Bug, AutonomyLevel autonomy = AutonomyLevel.L2) => new()
    {
        Kind = IntakeOutcomeKind.Ready,
        CaseKind = kind,
        BriefRef = TestData.Ref(ArtifactTypes.IntakeCaseBrief, "brief"),
        Routing = TestData.Routing(autonomy),
        RoutingRef = TestData.Ref(ArtifactTypes.PolicyRouting, "routing"),
    };

    public static CaseState Investigating(CaseKind kind = CaseKind.Bug, AutonomyLevel autonomy = AutonomyLevel.L2) =>
        Triaging().Apply(Ready(kind, autonomy), T0).WithActionsDone();

    public static InvestigationOutcome Diagnosed() => new()
    {
        Kind = InvestigationOutcomeKind.Diagnosed,
        Mode = InvestigationMode.Bug,
        Repo = TestData.Pin(T0),
        ReportRef = TestData.Ref(ArtifactTypes.InvestigationReport, "report"),
        DiagnosisRef = TestData.Ref(ArtifactTypes.DiagnosisReport, "diagnosis"),
        SpentUsd = 12,
    };

    public static CaseState Planning() => Investigating().Apply(Diagnosed(), T0).WithActionsDone();

    public static PlanningOutcome Proposal(RiskTier tier = RiskTier.Medium, int version = 1) => new()
    {
        Kind = PlanningOutcomeKind.ProposalReady,
        PlanVersion = version,
        ProposalRef = TestData.Ref(ArtifactTypes.ProposalPackage, $"proposal-v{version}"),
        OptionsRef = TestData.Ref(ArtifactTypes.PlanOptions, $"options-v{version}"),
        PlanSha256 = $"sha-v{version}",
        Risk = new RiskDecision
        {
            Ref = TestData.Ref(ArtifactTypes.PlanRisk, $"risk-v{version}"), Tier = tier, CaseCapUsd = 40, ApprovalValidity = TimeSpan.FromDays(7),
            PolicyVersion = "policy@2026.11.1", PolicyDecisionId = "pd",
        },
        ScopePaths = TestData.Scope,
        RecommendedOptionId = "A",
    };

    public static CaseState AwaitingApproval() => Planning().Apply(Proposal(), T0).WithActionsDone();

    public static GateOutcome Gate(GateKind kind, GateStatus status, params GateDecision[] decisions) => new(kind, $"case/{CaseId}/gate/1",
        new GateResult(status, decisions), new GateSpec
        {
            GateId = $"case/{CaseId}/gate/1", CaseId = CaseId, Tenant = TestData.Tenant, Kind = kind, Nonce = "n1", PlanVersion = 1,
            PlanSha256 = "sha-delta", Tier = RiskTier.Medium, RequesterOid = TestData.Requester, CaseOwnerOid = TestData.Owner,
            TrustedKeys = TrustedKeys.Empty, Calendar = BusinessCalendar.Standard(), Channel = TestData.Channel,
            Eligible = new Dictionary<string, IReadOnlyList<ActorRole>> { [TestData.Approver] = [ActorRole.PlanApprover] },
        });

    public static GateDecision Decision(DecisionKind kind, string oid = TestData.Approver, string? option = "A", decimal? newCap = null, InboxRef? comment = null) =>
        new(new VerifiedActor(oid, [ActorRole.PlanApprover], ActorActions.GateDecide, $"case/{CaseId}/gate/1", "n1", new string('a', 64),
            IdentitySource.Portal, T0, T0.AddMinutes(5), T0, ["mfa"], ["c1"], "k", "jti"), kind, option, comment, T0, NewCapUsd: newCap);

    public static CaseState AwaitingRepoLease() => AwaitingApproval()
        .Apply(Gate(GateKind.PlanApproval, GateStatus.Approved, Decision(DecisionKind.Approve)), T0)
        .Apply(new DriftResult(false, "7c1e9a4", []), T0).WithActionsDone();

    public static RepoLease Lease(int n = 1) => new($"repo/{TestData.Repo.Owner}/{TestData.Repo.Name}", $"{CaseId}:{n}", $"token-{n}",
        $"case/{CaseId}", TestData.Scope, T0, T0.AddHours(6));

    public static CaseState Implementing() => AwaitingRepoLease().WithLeaseRequested($"{CaseId}:1", T0).WithLease(Lease())
        .Apply(LeaseWait.Granted, T0).Apply(new DriftResult(false, "7c1e9a4", []), T0).WithActionsDone();

    public static ImplOutcome Impl(ImplOutcomeKind kind) => new()
    {
        Kind = kind,
        ChangesetRef = TestData.Ref(ArtifactTypes.ImplChangeset, $"changeset-{kind}"),
        HandoffNotesRef = kind == ImplOutcomeKind.BudgetExhausted ? TestData.Ref(ArtifactTypes.AgentHandoff, "notes") : null,
        RequestedScopePaths = kind == ImplOutcomeKind.ScopeChangeRequested ? ["src/Timekeeping.Domain/Punches/PunchPairing.cs"] : [],
    };

    public static CaseState Verifying() => Implementing().Apply(Impl(ImplOutcomeKind.Done), T0).WithActionsDone();

    public static VerifyOutcome Verify(VerifyOutcomeKind kind) => new()
    {
        Kind = kind,
        ReportRef = TestData.Ref(ArtifactTypes.VerifyReport, $"report-{kind}"),
        OutOfScopePaths = kind == VerifyOutcomeKind.ScopeViolation ? ["src/Other.cs"] : [],
        RecomputedTier = kind == VerifyOutcomeKind.ScopeViolation ? RiskTier.High : null,
    };

    public static CaseState Publishing() => Verifying().Apply(Verify(VerifyOutcomeKind.Pass), T0).Apply(new DriftResult(false, "7c1e9a4", []), T0).WithActionsDone();

    public static PrPublication Published(PublishOutcomeKind kind = PublishOutcomeKind.Opened) => new()
    {
        Kind = kind, Pr = new PrRef(TestData.Repo, 1488, "ssi-autodev", "autodev/AD-2026-004211/v1"), HeadSha = "c91f3e7",
    };

    public static CaseState InReview() => Publishing().Apply(Published(), T0).WithoutLease().WithActionsDone();

    public static PrState Pr(PrLifecycle state, CiConclusion? ci = null, long? runId = null) =>
        new(new PrRef(TestData.Repo, 1488), state, true, "c91f3e7", "7c1e9a4", "etag", false, ci, runId, T0);

    public static IReadOnlyList<CaseActionKind> Actions(this CaseState state) => [.. state.Outbox.Select(a => a.Kind)];
}
