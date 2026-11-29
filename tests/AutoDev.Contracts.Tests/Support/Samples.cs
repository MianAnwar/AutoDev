using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Audit;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Coordination;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Phases;
using AutoDev.Contracts.Security;

namespace AutoDev.Contracts.Tests.Support;

/// <summary>Realistic instances of every workflow and activity I/O record and every outcome variant (fictional data).</summary>
public static class Samples
{
    public const string CaseId = "AD-2026-004211";
    public const string Tenant = "ssi-core";
    public static readonly DateTimeOffset Now = new(2026, 11, 3, 15, 29, 26, 412, TimeSpan.Zero);

    public static readonly string Sha = new('a', 64);
    public static readonly RepoId Repo = new("ssi", "timekeeping-api");
    public static readonly RepoPin Pin = new(Repo, "main", "3f9a1c27b1e0d4c2e85a10f3d6b0e26c1a4e579b", Now, Ref(ArtifactTypes.RepoPin));
    public static readonly ChannelRef Channel = new(ChatPlatform.Slack, "T024BE7LD", "C07TKBUGS", "1793715525.001200");
    public static readonly InboxRef Inbox = new("slack:T024BE7LD:Ev0001", "slack", "restricted/prod/inbox/slack-Ev0001.json", Sha, Now);
    public static readonly ArtifactScope Scope = ArtifactScope.ForPhase(Tenant, CaseId, Now, PhaseKind.Implement, "a2");
    public static readonly PrRef Pr = new(Repo, 812, "ssi-autodev", "autodev/AD-2026-004211/v1");
    public static readonly SignedEnvelope Envelope = new("kid-dispatcher-1", Now, Now.AddHours(1), "n-1", "c2lnbmF0dXJl");
    public static readonly ActorRole[] ApproverRoles = [ActorRole.PlanApprover, ActorRole.TechLead];
    public static readonly ChatMessageRef Message = new(ChatPlatform.Slack, "C07TKBUGS", "1793715600.000100", "1793715525.001200");
    public static readonly CardCopy Card = new(ChatPlatform.Slack, "C07TKBUGS", "1793715700.000200");
    public static readonly TrustedKeys Keys = new([new TrustedKey("kid-signer-1", KeyPurpose.ActorToken, "MFkw", Now.AddDays(-1), Now.AddDays(30))]);

    public static ArtifactRef Ref(string type) => new("art_01JC4V2D8F0H2K4M6P8R0T2V4X", Sha, type);

    public static VerifiedActor Actor => new("00000000-0000-0000-0000-00000000a001", ApproverRoles, ActorActions.GateDecide,
        "case/AD-2026-004211/gate/2", "nonce-1", Sha, IdentitySource.Slack, Now, Now.AddMinutes(5), null, [], [], "kid-signer-1", "jti-1",
        Decision: DecisionKind.Approve, Option: "A");

    public static RoutingDecision Routing => new()
    {
        Ref = Ref(ArtifactTypes.PolicyRouting), InScope = true, Autonomy = AutonomyLevel.L2, PolicyVersion = "pol-2026.11.1", PolicyDecisionId = "pd-1",
        Repo = Repo, BaseBranch = "main", Component = "timekeeping", Lobs = ["ALPHA", "GAMMA"], Team = "timekeeping-core",
        CaseOwnerOid = "oid-co", TriageOwnerOid = "oid-triage", JiraProject = "TK", ShadowChannel = Channel with { Channel = "C0SHADOW" },
        ForkOwner = "ssi-autodev",
    };

    public static RiskDecision Risk => new()
    {
        Ref = Ref(ArtifactTypes.PlanRisk), Tier = RiskTier.Medium, Quorum = 1, RequiredRoles = [ActorRole.PlanApprover],
        RoleSlots = [new RoleSlot([ActorRole.PlanApprover])], CaseCapUsd = 40m, DiffLineCap = 400, ApprovalValidity = TimeSpan.FromDays(7),
        PolicyVersion = "pol-2026.11.1", PolicyDecisionId = "pd-2",
    };

    public static GateSpec Gate => new()
    {
        GateId = "case/AD-2026-004211/gate/2", CaseId = CaseId, Tenant = Tenant, Kind = GateKind.PlanApproval, PlanVersion = 1, PlanSha256 = Sha,
        BaseSha = Pin.BaseSha, Nonce = "nonce-1", Tier = RiskTier.Medium, Quorum = 1, RequiredRoles = [ActorRole.PlanApprover],
        RoleSlots = [new RoleSlot([ActorRole.PlanApprover])],
        Eligible = new Dictionary<string, IReadOnlyList<ActorRole>> { ["oid-chen"] = ApproverRoles, ["oid-alvarez"] = [ActorRole.PlanApprover, ActorRole.CaseOwner] },
        AllowedDecisions = [DecisionKind.Approve, DecisionKind.Reject, DecisionKind.RequestChanges], RequesterOid = "oid-okafor", CaseOwnerOid = "oid-alvarez",
        Ladder = [new ReminderRung(TimeSpan.FromHours(4), false), new ReminderRung(TimeSpan.FromHours(8), false, ReminderAudience.TeamChannel),
            new ReminderRung(TimeSpan.FromDays(3), true)],
        TrustedKeys = Keys, Calendar = BusinessCalendar.Standard(-300), Expiry = TimeSpan.FromDays(5), OpenedAt = Now, PolicyVersion = "pol-2026.11.1",
        Channel = Channel, Subject = Ref(ArtifactTypes.ProposalPackage), ScopePaths = ["src/Timekeeping/Overtime.cs"],
        CodeownerOids = ["oid-chen", "oid-larsen"], EngineeringManagerOids = ["oid-kim"],
    };

    public static AgentBudget AgentBudget => new(60, 3_500_000, TimeSpan.FromMinutes(45), 10m);

    public static SandboxLease Sandbox => new("sbx-01", "10.20.30.40:7443", SandboxMode.Writable, "ar_01JC4V2D8F0H2K4M6P8R0T2V4X", 1, Now.AddHours(2), "sha256:" + Sha);

    public static RepoLease Lease => new("repo/ssi/timekeeping-api", "AD-2026-004211:1", "tok-1", "case/AD-2026-004211", ["src/Timekeeping/Overtime.cs"],
        Now, Now.AddHours(6), Envelope with { KeyId = "kid-lease-1" });

    public static RedactionResult Redaction => new(Ref(ArtifactTypes.ChatRawEvent), Ref(ArtifactTypes.IntakeRedacted), Ref(ArtifactTypes.IntakeRedactionReport),
        true, false, true, new Dictionary<string, int> { ["PERSON"] = 2, ["MRN"] = 1 }, Ref(ArtifactTypes.IntakeRedactionMap), InjectionSuspected: true);

    public static CaseStatus Status => new()
    {
        CaseId = CaseId, Tenant = Tenant, State = CaseStateName.Implementing, StateEnteredAt = Now, Kind = CaseKind.Bug, Tier = RiskTier.Medium,
        Autonomy = AutonomyLevel.L2, Pr = Pr, JiraKey = "TK-1042", PlanVersion = 1, ImplementAttempt = 2, SpentUsd = 3.21m, CaseCapUsd = 40m,
    };

    public static CaseSnapshot Snapshot => new()
    {
        State = CaseStateName.Parked, PriorState = CaseStateName.Implementing, StateEnteredAt = Now, Kind = CaseKind.Bug, Mode = InvestigationMode.Bug,
        Autonomy = AutonomyLevel.L2, Tier = RiskTier.Medium, ApprovedTier = RiskTier.Medium, Routing = Routing, Repo = Pin,
        ScopePaths = ["src/Timekeeping/Overtime.cs"], PlanVersion = 1, PlanSha256 = Sha, ApprovedOptionId = "A", ApprovedAt = Now, ApproverOids = ["oid-chen"],
        LatestArtifacts = new Dictionary<string, ArtifactRef> { [ArtifactTypes.PlanOptions] = Ref(ArtifactTypes.PlanOptions) },
        PhaseAttempts = new Dictionary<string, int> { ["implement"] = 2 },
        Counters = new CaseCounters { ImplementAttempts = 2, IncompleteReruns = new Dictionary<string, int> { ["verify"] = 1 }, GatesOpened = 2 },
        Pr = Pr, Jira = new JiraLink("TK-1042", "https://jira.example/browse/TK-1042", true), CaseCard = Message, CaseCapUsd = 40m, SpentUsd = 3.21m,
        ParkReason = ParkReason.LlmUnavailable, ParkErrorType = ErrorTypes.LlmUnavailable, ParkedAt = Now,
        PendingMessages = [new InboundMessage(CaseId, Channel.ThreadKey(), Inbox, InboundMessageKind.ThreadReply, Now, "oid-rivera", Envelope)],
        TrustedKeys = Keys, ConfigSnapshot = Ref(ArtifactTypes.CaseManifest), PolicyVersion = "pol-2026.11.1", StartVerified = true,
    };

    public static PhaseInput Phase => new(Tenant, CaseId, Now, PhaseKind.Implement, 2,
        [Ref(ArtifactTypes.PlanOptions), Ref(ArtifactTypes.GateDecision), Ref(ArtifactTypes.VerifyReport)], Ref(ArtifactTypes.CaseManifest), Pin,
        PhaseBudget.For(PhaseKind.Implement, 40m, 3.21m, Effort.High), "retry",
        new PhaseParameters { Mode = InvestigationMode.Bug, PlanVersion = 1, PlanSha256 = Sha, ApprovedOptionId = "A", ApprovedTier = RiskTier.Medium,
            ApprovedScope = ["src/Timekeeping/Overtime.cs"], Lease = Lease, Routing = Routing, InboxRefs = [Inbox], Channel = Channel, Synthetic = true });

    /// <summary>Every sample, named.</summary>
    public static IReadOnlyList<(string Name, object Value)> All() =>
    [
        // Case workflow I/O, signals and updates
        ("CaseStart", new CaseStart(Tenant, CaseId, Channel, Inbox, "oid-okafor", Now)),
        ("CaseStart+snapshot", new CaseStart(Tenant, CaseId, Channel, Inbox, "oid-okafor", Now, "AD-2026-004100", false, Snapshot)),
        ("CaseSnapshot", Snapshot),
        ("CaseStatus", Status),
        ("CaseOutcome", new CaseOutcome(CaseId, CaseStateName.Completed, Pr, [Ref(ArtifactTypes.PrPublication)], 5.37m)),
        ("CaseAck", new CaseAck(CaseId, CaseStateName.Triaging)),
        ("InboundMessage", new InboundMessage(CaseId, Channel.ThreadKey(), Inbox, InboundMessageKind.FirstMessage, Now, "oid-okafor", Envelope)),
        ("PrEvent", new PrEvent(CaseId, "d-1", PrEventKind.ReviseCommand, Repo, 812, Pin.BaseSha, Now, 99001, "mchen", Envelope)),
        ("CiEvent", new CiEvent(CaseId, "d-2", Repo, 812, Pin.BaseSha, 7001, "ci", CiConclusion.Failure, Now, Envelope)),
        ("RepoLease", Lease),
        ("LeaseLost", new LeaseLost("repo/ssi/timekeeping-api", "AD-2026-004211:1", "case/AD-2026-004211", LeaseLostReason.Expired, Now, Envelope)),
        ("PauseCommand", new PauseCommand("pc-1", PauseLevel.K2, new KillSwitchScope(KillSwitchScopeKind.Repo, Repo.FullName()), "phi_egressed", Now, Envelope)),
        ("Nudge", new Nudge(NudgeReason.BreakerClosed, Now)),
        ("ResumeRequest", new ResumeRequest(["token-apo", "token-sec"], "pc-1", Inbox)),
        ("RerunPhaseRequest", new RerunPhaseRequest("token", PhaseKind.Plan, 1, RerunMode.Override, "operator_rerun", Ref(ArtifactTypes.CaseManifest), Inbox, Pin)),
        ("CaseCommand", new CaseCommand("token", Inbox)),
        ("AdjustBudgetRequest", new AdjustBudgetRequest("case/AD-2026-004211/gate/4", 60m, ["token-co"], Ref(ArtifactTypes.GateDecision))),

        // Coordinator
        ("RepoCoordinatorState", new RepoCoordinatorState(Repo,
            [new LeaseRecord("AD-2026-004211:1", "case/AD-2026-004211", ["src/a.cs"], "tok-1", Now, Now.AddHours(6))],
            [new LeaseAcquire("case/AD-2026-004300", "AD-2026-004300:1", ["src/a.cs"], Now)],
            [new SoftClaim("case/AD-2026-004100", ["src/b.cs"], Pr, Now)], 12)),
        ("LeaseRequest", new LeaseRequest("repo/ssi/timekeeping-api", Repo, "case/AD-2026-004211", "AD-2026-004211:1", ["src/a.cs"], Now)),
        ("LeaseRelease", new LeaseRelease("repo/ssi/timekeeping-api", "AD-2026-004211:1", KeepSoftClaim: true)),
        ("RepoLeaseView", new RepoLeaseView(Repo, [], [], [])),

        // Phases
        ("PhaseInput", Phase),
        ("IntakeOutcome.Ready", IntakeOutcome.Ready(CaseKind.Bug, false, Ref(ArtifactTypes.IntakeCaseBrief), Ref(ArtifactTypes.PolicyRouting), Routing) with
            { SafetyFlagsRef = Ref(ArtifactTypes.IntakeSafetyFlags), PhiFound = true, SpentUsd = 0.06m }),
        ("IntakeOutcome.NeedsClarification", IntakeOutcome.NeedsClarification(Ref(ArtifactTypes.IntakeQuestions))),
        ("IntakeOutcome.Duplicate", IntakeOutcome.Duplicate(Ref(ArtifactTypes.IntakeDuplicateVerdict), "AD-2026-003999", 0.93)),
        ("IntakeOutcome.OutOfScope", IntakeOutcome.OutOfScope("divested_lob", Ref(ArtifactTypes.PolicyRouting))),
        ("IntakeOutcome.Incomplete", IntakeOutcome.Incomplete([Ref(ArtifactTypes.IntakeRedacted)])),
        .. Enum.GetValues<InvestigationOutcomeKind>().Select(k => ($"InvestigationOutcome.{k}", (object)new InvestigationOutcome
        {
            Kind = k, Mode = k == InvestigationOutcomeKind.ImpactAnalyzed ? InvestigationMode.Feature : InvestigationMode.Bug, Repo = Pin,
            RepoMapRef = Ref(ArtifactTypes.RepoMap), ReportRef = Ref(ArtifactTypes.InvestigationReport), Repro = ReproStatus.Reproduced,
            DiagnosisRef = Ref(ArtifactTypes.DiagnosisReport), Confidence = 0.82, RefusalCategory = k == InvestigationOutcomeKind.Refused ? "cyber" : null,
        })),
        .. Enum.GetValues<PlanningOutcomeKind>().Select(k => ($"PlanningOutcome.{k}", (object)new PlanningOutcome
        {
            Kind = k, PlanVersion = 2, ProposalRef = Ref(ArtifactTypes.ProposalPackage), PlanSha256 = Sha, Risk = Risk, EstimateUsd = 6.5m,
            OptionsRef = Ref(ArtifactTypes.PlanOptions), CritiqueRef = Ref(ArtifactTypes.PlanCritique), RecommendedOptionId = "A",
            ScopePaths = ["src/Timekeeping/Overtime.cs"], NewFiles = ["tests/OvertimeTests.cs"],
        })),
        .. Enum.GetValues<ImplOutcomeKind>().Select(k => ($"ImplOutcome.{k}", (object)new ImplOutcome
        {
            Kind = k, Effort = Effort.High, ChangesetRef = Ref(ArtifactTypes.ImplChangeset), ResultRef = Ref(ArtifactTypes.ImplResult),
            RequestedScopePaths = k == ImplOutcomeKind.ScopeChangeRequested ? ["src/Payroll/Rates.cs"] : [],
            BudgetStop = k == ImplOutcomeKind.BudgetExhausted ? AgentBudgetStop.InputTokens : null, FilesChanged = 2, DiffLines = 41, SpentUsd = 1.22m,
        })),
        .. Enum.GetValues<VerifyOutcomeKind>().Select(k => ($"VerifyOutcome.{k}", (object)new VerifyOutcome
        {
            Kind = k, ReportRef = Ref(ArtifactTypes.VerifyReport), FindingsRef = Ref(ArtifactTypes.ReviewFindings),
            FailReasons = k == VerifyOutcomeKind.Fail ? ["tests_failed"] : [], OutOfScopePaths = k == VerifyOutcomeKind.ScopeViolation ? ["src/Payroll/Rates.cs"] : [],
            RecomputedTier = k == VerifyOutcomeKind.ScopeViolation ? RiskTier.High : null, DiffLines = 41,
        })),
        .. Enum.GetValues<PublishOutcomeKind>().Select(k => ($"PrPublication.{k}", (object)new PrPublication
        {
            Kind = k, Pr = Pr, Branch = Pr.HeadBranch, HeadSha = Pin.BaseSha, Supersedes = k == PublishOutcomeKind.Opened ? Pr with { Number = 799 } : null,
            PublicationRef = Ref(ArtifactTypes.PrPublication), NarrativeRef = Ref(ArtifactTypes.PrNarrative),
        })),
        .. Enum.GetValues<LearningOutcomeKind>().Select(k => ($"LearningOutcome.{k}", (object)new LearningOutcome
            { Kind = k, RetroRef = Ref(ArtifactTypes.LearningRetro), EvalCandidateRefs = [Ref(ArtifactTypes.EvalCandidate)] })),

        // Gates
        ("GateSpec", Gate),
        ("GateSpec+stepUp", Gate with { Tier = RiskTier.High, RequiresStepUp = true, RequiredAuthContext = "c1", PortalOnly = true }),
        ("GateDecisionRequest", new GateDecisionRequest(Gate.GateId, 1, Sha, "nonce-1", "token", DecisionKind.Approve, "A", Inbox, Card, true, false, null)),
        ("GateDecision", new GateDecision(Actor, DecisionKind.Approve, "A", Inbox, Now, "token", EffectiveRoles: [ActorRole.PlanApprover])),
        ("GateDecision.Answer", GateDecision.Answer(Inbox, Now)),
        ("GateResult", new GateResult(GateStatus.Approved, [new GateDecision(Actor, DecisionKind.Approve, "A", null, Now)], [Card])),
        ("ReassignRequest", new ReassignRequest("token", [new EligibleApprover("oid-larsen", [ActorRole.TechLead])])),
        ("GateCommand", new GateCommand("token", Inbox)),
        ("GateView", new GateView(Gate.GateId, GateKind.PlanApproval, GateStatus.Open, "nonce-1", 1, Sha, Now, 0, [Card])),
        ("GateView+stepUp", new GateView(Gate.GateId, GateKind.BudgetExtension, GateStatus.Open, "nonce-9", 1, Sha, Now, 0, [], true, "c1", true, true,
            new BudgetRequestInfo(38m, 6m, 20m, 40m, 40m))),
        ("GateCardAction", new GateCardAction(CaseId, Gate.GateId, 1, Sha, "nonce-1", DecisionKind.Approve, "A")),

        // Artifacts and audit
        ("ArtifactRef", Ref(ArtifactTypes.ImplChangeset)),
        ("ArtifactManifest", new ArtifactManifest("art_01JC4V2D8F0H2K4M6P8R0T2V4X", Sha, ArtifactTypes.ImplChangeset, 2, "text/x-diff", 3184, CaseId, Tenant,
            "implement", 2, "case/AD-2026-004211/implement/a2", "f3d6b0e2-6c1a-4e57-9b8e-2a41c7d09f35",
            new ManifestProducer("agent", "implementer", "3.2.0", "agent-runner-implement-2026.11.03.2", "claude-opus-5-5", "high", "51e0c9", "cfg_2026-11-01.3"),
            [ManifestInput.From(Ref(ArtifactTypes.PlanOptions))], new ManifestClassification(DataClasses.InternalCode, false, "n/a (repo content)", TrustLabel.UntrustedDerived),
            new ManifestUsage(32100, 61500, 0, 1186000, 27400, 1.2211m), new ManifestRetention(RetentionClass.CaseArtifact, new DateOnly(2027, 11, 3), false),
            new ManifestEncryption("kv-autodev-clean-cmk/7"), "8c1f4e6a2b0d9e7f5a3c1b9d8e6f4a2c", null, Now)),
        ("LedgerEventInput", new LedgerEventInput(Tenant, CaseId, "gate:2:decided", ActorKind.Human, "oid-chen", "gate.decided", "case/AD-2026-004211/gate/2",
            Sha, "pol-2026.11.1", "pd-2", "8c1f4e6a2b0d9e7f5a3c1b9d8e6f4a2c", Now)),
        ("LedgerReceipt", new LedgerReceipt(42, Sha, false)),
        ("LedgerVerification", new LedgerVerification(true, 42, null, null, Sha)),
        ("TrustedKeys", Keys),

        // Chat
        ("CaseCard", new CaseCard(Tenant, CaseId, CardTypes.Case, Channel, CaseStateName.InReview, InvestigationMode.Bug, RiskTier.Medium,
            Ref(ArtifactTypes.IntakeCaseBrief), Ref(ArtifactTypes.ProposalPackage), Pr, "TK-1042", false, Message, null, 5.37m)),
        ("ChatMessageRef", Message),
        ("ThreadMessageRequest", new ThreadMessageRequest(Tenant, CaseId, Channel, ThreadMessageKind.PrOpened, "pr-opened", [Ref(ArtifactTypes.PrPublication)], null, Pr)),
        ("GateCardDelivery", new GateCardDelivery([Card, Card with { RecipientOid = "oid-chen", Channel = "D0DM" }], false)),
        ("GateReminderRequest", new GateReminderRequest(Gate, Gate.Ladder[0], 0)),
        ("GateCardUpdate", new GateCardUpdate(Gate, GateStatus.Approved, [new GateDecision(Actor, DecisionKind.Approve, "A", null, Now)], [Card])),
        ("PrivateNoticeRequest", new PrivateNoticeRequest(Tenant, CaseId, Channel, "oid-okafor", PrivateNoticeKind.PhiFound, "phi-notice")),
        ("DirectMessageRequest", new DirectMessageRequest(Tenant, CaseId, ChatPlatform.Teams, "oid-chen", DirectMessageKind.PortalLink, "portal-link:2", Gate.GateId)),
        ("OpsNoticeRequest", new OpsNoticeRequest(Tenant, CaseId, OpsNoticeKind.Parked, "parked:1", CaseStateName.Parked, ErrorTypes.SpendLimit)),
        ("RenderProposalRequest", new RenderProposalRequest(Scope, 1, Ref(ArtifactTypes.PlanOptions), Ref(ArtifactTypes.PlanCritique), Ref(ArtifactTypes.PlanRisk),
            ChatPlatform.Slack, 6.5m, false, Ref(ArtifactTypes.DiagnosisReport), null, Ref(ArtifactTypes.ReproResult), Ref(ArtifactTypes.IntakeQuarantine))),
        ("ProposalRendering", new ProposalRendering(Ref(ArtifactTypes.ProposalPackage), Sha)),

        // Jira
        ("JiraIssueRequest", new JiraIssueRequest(Scope, "TK", CaseKind.Bug, Ref(ArtifactTypes.IntakeCaseBrief), false, "timekeeping", Severity.S2, "oid-okafor")),
        ("JiraLink", new JiraLink("TK-1042", "https://jira.example/browse/TK-1042", true, Ref(ArtifactTypes.JiraLink))),
        ("JiraTransitionRequest", new JiraTransitionRequest(Tenant, CaseId, "TK-1042", JiraTarget.InReview, "jira:in-review")),
        ("JiraAssignRequest", new JiraAssignRequest(Tenant, CaseId, "TK-1042", "oid-alvarez", "jira:assign")),
        ("JiraCommentRequest", new JiraCommentRequest(Tenant, CaseId, "TK-1042", JiraCommentKind.PrOpened, "jira:pr", [Ref(ArtifactTypes.PrPublication)], Pr, "oid-okafor")),
        ("PrivacyTicketRequest", new PrivacyTicketRequest(Tenant, CaseId, PrivacyTicketKind.PhiFound, "privacy:1", Ref(ArtifactTypes.IntakeRedactionReport), Channel)),
        ("TicketRef", new TicketRef("PRIV-77", true)),

        // Ingest
        ("StoreRawMessageRequest", new StoreRawMessageRequest(Scope, Inbox)),
        ("RedactionRequest", new RedactionRequest(Scope, Ref(ArtifactTypes.ChatRawEvent), HumanTextKind.FirstMessage)),
        ("IngestHumanTextRequest", new IngestHumanTextRequest(Scope, Inbox, HumanTextKind.GateComment)),
        ("RedactionResult", Redaction),
        ("OutboundScanRequest", new OutboundScanRequest(Scope, OutboundTarget.PrBody, Ref(ArtifactTypes.PrNarrative), "pr-body")),
        ("DlpResult", new DlpResult(DlpVerdict.Blocked, Ref(ArtifactTypes.DlpResult), ["MRN"])),

        // Artifacts, ledger
        ("AttemptManifestRequest", new AttemptManifestRequest(Scope, "case/AD-2026-004211/implement/a2", "run-1", [Ref(ArtifactTypes.ImplChangeset)], "Done")),
        ("GateDecisionRecord", new GateDecisionRecord(Scope with { Phase = StoragePhases.Gate }, Gate.GateId, GateKind.PlanApproval, 1, Sha, "nonce-1",
            GateStatus.Approved, [new GateDecision(Actor, DecisionKind.Approve, "A", null, Now, "token")])),
        ("EscalationPackageRequest", new EscalationPackageRequest(Scope, CaseStateName.Verifying, "verify_failed_3", [Ref(ArtifactTypes.VerifyReport)], 12.4m)),
        ("SupersedeRequest", new SupersedeRequest(Tenant, CaseId, ["art_1", "art_2"], "case/AD-2026-004211/plan/v2", "replan")),
        ("ProvenanceRequest", new ProvenanceRequest(Scope with { Phase = StoragePhases.Publish, AttemptLabel = "a1" }, 1, Sha, ["oid-chen"],
            Ref(ArtifactTypes.ImplChangeset), Ref(ArtifactTypes.VerifyReport), [Ref(ArtifactTypes.PrNarrative), Ref(ArtifactTypes.ReviewFindings)], "pol-2026.11.1", "TK-1042")),
        ("ArtifactFactsRequest", new ArtifactFactsRequest(Ref(ArtifactTypes.PlanOptions), "A", Pin)),
        ("ArtifactFacts", new ArtifactFacts(new Dictionary<string, string> { [FactKeys.RecommendedOption] = "A", [FactKeys.EstimateUsd] = "6.5" },
            ["src/Timekeeping/Overtime.cs"], ["tests/Timekeeping.Tests/OvertimeRoundingTests.cs"], [])),
        ("CaseTransitionRecord", new CaseTransitionRecord(Tenant, CaseId, CaseStateName.Verifying, CaseStateName.Publishing, "outcome:Pass", "t-17", Now, Status)),

        // Repo
        ("DriftCheckRequest", new DriftCheckRequest(Pin, ["src/Timekeeping/Overtime.cs"])),
        ("DriftResult", new DriftResult(true, "b1e0d4", ["src/Timekeeping/Overtime.cs"], Pin with { BaseSha = "b1e0d4" })),
        ("LeaseValidityRequest", new LeaseValidityRequest("repo/ssi/timekeeping-api", "AD-2026-004211:1", "tok-1")),
        ("LeaseValidity", new LeaseValidity(false, "expired")),

        // Work context
        ("DuplicateSearchRequest", new DuplicateSearchRequest(Scope, Ref(ArtifactTypes.IntakeCaseBrief), Repo)),
        ("DuplicateCandidates", new DuplicateCandidates([new DuplicateCandidate("AD-2026-003999", "case", 0.71)], Ref(ArtifactTypes.IntakeDuplicateCandidates))),
        ("OverlapRequest", new OverlapRequest(Scope, Repo, ["src/Timekeeping/Overtime.cs"], Ref(ArtifactTypes.IntakeCaseBrief), "TK-1042")),
        ("OverlapReport", new OverlapReport(true, [new OverlapItem(OverlapKind.SoftClaim, "AD-2026-004100", ["src/Timekeeping/Overtime.cs"])], Ref(ArtifactTypes.OverlapReport),
            Ref(ArtifactTypes.IntakeDuplicateCandidates))),
        ("ReviewCommentsRequest", new ReviewCommentsRequest(Scope, Pr, 99001, "mchen", Pin.BaseSha, Now)),
        ("ReviewComments", new ReviewComments(true, null, "oid-chen", Sha, [Redaction], [["src/a.cs", "tests/a.Tests.cs"]])),
        ("RevisionBuildRequest", new RevisionBuildRequest(Scope, 1, "oid-chen", Sha, [Ref(ArtifactTypes.IntakeRedacted)], [], ["src/a.cs"], ["src/a.cs", "src/b.cs"])),
        ("RevisionRequestResult", new RevisionRequestResult(true, null, Ref(ArtifactTypes.RevisionRequest), ["src/a.cs"])),
        ("CiSummaryRequest", new CiSummaryRequest(ArtifactScope.ForReview(Tenant, CaseId, Now, 1), Pr, 7001, Pin.BaseSha)),
        ("CiSummaryResult", new CiSummaryResult(CiConclusion.Failure, 1, 2, Ref(ArtifactTypes.CiSummary))),

        // Policy and validation
        ("RoutingPolicyRequest", new RoutingPolicyRequest(Scope, Ref(ArtifactTypes.IntakeCaseBrief), Channel, Ref(ArtifactTypes.IntakeSafetyFlags))),
        ("RoutingDecision", Routing),
        ("RiskPolicyRequest", new RiskPolicyRequest(Scope, RiskSubject.Changeset, Ref(ArtifactTypes.ImplChangeset), Pin, CaseKind.Bug, "A", true, RiskTier.Medium,
            ["src/a.cs"], 120, Ref(ArtifactTypes.PlanOptions))),
        ("RiskDecision", Risk with { OutOfScopePaths = ["src/Payroll/Rates.cs"], ExceedsApprovedTier = true }),
        ("ApproverSnapshotRequest", new ApproverSnapshotRequest(Scope, Repo, ["src/a.cs"], "timekeeping-core", "oid-okafor", "oid-alvarez")),
        ("ApproverSnapshot", new ApproverSnapshot(Gate.Eligible, "oid-kim", "pol-2026.11.1")),
        ("GateSpecRequest", new GateSpecRequest
        {
            GateId = Gate.GateId, CaseId = CaseId, Tenant = Tenant, Kind = GateKind.BudgetExtension, Nonce = "nonce-9", Channel = Channel, RequesterOid = "oid-okafor",
            CaseOwnerOid = "oid-alvarez", OpenedAt = Now, AllowedDecisions = [DecisionKind.Approve, DecisionKind.Reject], Risk = Risk, Repo = Repo,
            Budget = new BudgetRequestInfo(38.1m, 6m, 20m, 40m, 40m), OverlapRef = Ref(ArtifactTypes.ProposalPackage),
        }),
        ("ChangesetValidationRequest", new ChangesetValidationRequest(Scope, Ref(ArtifactTypes.ImplChangeset), Pin, ["src/a.cs"], [], [], ValidationStage.Publish)),
        ("ChangesetValidation", new ChangesetValidation(false, [new ChangesetViolation(ChangesetViolationCodes.BidiUnicode, "src/a.cs")], 1, 3)),

        // GitHub
        ("PrRef", Pr),
        ("PrState", new PrState(Pr, PrLifecycle.Open, true, Pin.BaseSha, "b1e0d4", "W/\"etag\"", false, CiConclusion.Failure, 7001, Now)),
        ("CommitRequest", new CommitRequest(Scope, Pin, "ssi-autodev", "autodev/AD-2026-004211/v1", Ref(ArtifactTypes.ImplChangeset),
            new CommitTrailers(CaseId, 1, Sha, "oid-okafor", ["oid-chen"], "implementer/3.2.0 claude-opus-5-5 effort=high"), Pin.BaseSha, Lease)),
        ("CommitResult", new CommitResult("autodev/AD-2026-004211/v1", "c0ffee", "7ree", false)),
        ("OpenPrRequest", new OpenPrRequest(Scope, Repo, "main", "ssi-autodev", "autodev/AD-2026-004211/v1", Ref(ArtifactTypes.PrNarrative),
            Ref(ArtifactTypes.PrProvenance), PrLabels.ForNewPr(RiskTier.Medium, AutonomyLevel.L2, CaseKind.Feature))),
        ("PrUpdateRequest", new PrUpdateRequest(Scope, Pr, Ref(ArtifactTypes.PrNarrative), Ref(ArtifactTypes.PrProvenance))),
        ("ReviewerRequest", new ReviewerRequest(Pr, CaseId, ["oid-chen"], ["timekeeping-core"])),
        ("ReviewerResult", new ReviewerResult(true, ReviewerFallback.TeamReviewers)),
        ("PrCommentRequest", new PrCommentRequest(Pr, CaseId, "stopped", PrCommentKind.Stopped, [])),
        ("PrCommentRef", new PrCommentRef(5501, false)),
        ("PrLabelRequest", new PrLabelRequest(Pr, CaseId, [PrLabels.Stopped])),
        ("CiRerunRequest", new CiRerunRequest(Pr, CaseId, 7001, "oid-alvarez")),

        // LLM and agents
        ("LlmStepInput", new LlmStepInput(Scope, PhaseKind.Implement, 2, "change-reviewer", "4.1.0", Sha, [Ref(ArtifactTypes.ImplChangeset)], Ref(ArtifactTypes.CaseManifest))),
        ("LlmStepResult", new LlmStepResult(LlmStepStatus.Ok, Ref(ArtifactTypes.ReviewFindings), [], 0.31m, 41000)),
        ("AgentRunInput", new AgentRunInput
        {
            AgentRunId = "ar_01JC4V2D8F0H2K4M6P8R0T2V4X", Agent = AgentKind.Implementer, Scope = Scope, Effort = Effort.High,
            Inputs = [Ref(ArtifactTypes.PlanOptions)], ConfigSnapshot = Ref(ArtifactTypes.CaseManifest), Pin = Pin, Sandbox = Sandbox, Budget = AgentBudget,
            Feedback = [Ref(ArtifactTypes.VerifyReport)], ApprovedScope = ["src/a.cs"], ApprovedTier = RiskTier.Medium,
        }),
        ("AgentRunResult", new AgentRunResult
        {
            Status = AgentRunStatus.BudgetExhausted, OutputRef = Ref(ArtifactTypes.ImplChangeset), CheckpointRef = Ref(ArtifactTypes.AgentCheckpoint),
            BudgetStop = AgentBudgetStop.InputTokens, Turns = 17, ToolCalls = 24, CostUsd = 1.22m,
            TranscriptRef = Ref(ArtifactTypes.AgentTranscript), TranscriptSegments = [Ref(ArtifactTypes.AgentTranscript), Ref(ArtifactTypes.AgentTranscript)],
            HandoffNotesRef = Ref(ArtifactTypes.AgentHandoff), Sandbox = Sandbox with { SandboxId = "sbx-02", Attempt = 2 },
        }),
        ("AgentRunResult.Reproducer", new AgentRunResult
        {
            Status = AgentRunStatus.Completed, OutputRef = Ref(ArtifactTypes.ReproPatch), Turns = 9, ToolCalls = 14, CostUsd = 0.61m,
            ReproTestNames = ["Timekeeping.Tests.OvertimeRoundingTests.Rounds_to_quarter_hour"],
        }),

        // Sandbox and verification
        ("SandboxRequest", new SandboxRequest(Scope, "ar_01JC4V2D8F0H2K4M6P8R0T2V4X", 1, SandboxMode.Writable, Pin, Ref(ArtifactTypes.AgentWorkspacePatch))
            { WritableScope = ["src/Timekeeping/Overtime.cs", "tests/**"] }),
        ("SandboxReacquireRequest", new SandboxReacquireRequest(Scope, Sandbox.RunId, Sandbox, 2, Pin, Ref(ArtifactTypes.AgentWorkspacePatch))
            { WritableScope = ["src/Timekeeping/Overtime.cs", "tests/**"] }),
        ("SandboxReacquireResponse", new SandboxReacquireResponse(Sandbox with { SandboxId = "sbx-02", Attempt = 2 })),
        ("SandboxLease", Sandbox),
        ("SandboxReleaseRequest", new SandboxReleaseRequest(Tenant, CaseId)),
        ("PinRepoRequest", new PinRepoRequest(Scope, Repo, "main")),
        ("RepoPin", Pin),
        ("RepoMapRequest", new RepoMapRequest(Scope, Pin)),
        ("EvidenceValidationRequest", new EvidenceValidationRequest(Scope, Pin, Ref(ArtifactTypes.InvestigationReport))),
        ("EvidenceValidation", new EvidenceValidation(5, 1, Ref(ArtifactTypes.InvestigationValidation))),
        ("ChangesetExtractionRequest", new ChangesetExtractionRequest(Scope, Sandbox)),
        ("ChangesetExtraction", new ChangesetExtraction(Ref(ArtifactTypes.ImplChangeset), 2, 41)),
        ("ReproConfirmRequest", new ReproConfirmRequest(Scope, Pin, Ref(ArtifactTypes.ReproPatch)) { ReproTestNames = ["Timekeeping.Tests.OvertimeRoundingTests.Rounds_to_quarter_hour"] }),
        ("ReproConfirmation", new ReproConfirmation(ReproStatus.Reproduced, 3, 3, true, Ref(ArtifactTypes.ReproResult))),
        ("VerificationRequest", new VerificationRequest(Scope, Pin, Ref(ArtifactTypes.ImplChangeset), Ref(ArtifactTypes.ReproPatch), Ref(ArtifactTypes.PlanOptions))),
        ("VerificationResult", new VerificationResult(true, false, 412, 1, false, false, 1, 0, Ref(ArtifactTypes.VerifyReport), [Ref(ArtifactTypes.VerifyAttachment)])),

        // FinOps, control and ops
        ("CostReportRequest", new CostReportRequest(Tenant, new DateOnly(2026, 11, 2))),
        ("CostReport", new CostReport(Tenant, new DateOnly(2026, 11, 2), 341.12m, CostReportSource.LegacyCostReport, Ref(ArtifactTypes.FinOpsCostReport))),
        ("CostReconciliationRequest", new CostReconciliationRequest(Tenant, new DateOnly(2026, 11, 2), new CostReport(Tenant, new DateOnly(2026, 11, 2), 341.12m, CostReportSource.AnalyticsApi))),
        ("CostReconciliation", new CostReconciliation(339.9m, 341.12m, 0.36m, false, 2)),
        ("KeyRotationRequest", new KeyRotationRequest(Tenant, "prod-agents")),
        ("KeyRotationResult", new KeyRotationResult("key-77", Now.AddDays(2), true)),
        ("ControlStateRequest", new ControlStateRequest(Tenant, Repo, Channel.ThreadKey(), "implementer/3.2.0")),
        ("ControlState", new ControlState([new KillSwitchState("ks-1", PauseLevel.K2, new KillSwitchScope(KillSwitchScopeKind.Repo, Repo.FullName()), "phi_egressed", Now, "pc-1")],
            "pol-2026.11.1", Ref(ArtifactTypes.CaseManifest), false, TenantBudgetState.TriageOnly, false, Now)),
        ("TrustedKeysRequest", new TrustedKeysRequest(Tenant)),
        ("CaseBudgetRequest", new CaseBudgetRequest(Tenant, CaseId)),
        ("CaseBudget", new CaseBudget(Tenant, CaseId, RiskTier.Medium, 40m, 40m, 38.1m, 0.8m)),
        ("CaseBudgetAdjustment", new CaseBudgetAdjustment(Tenant, CaseId, 60m, BudgetAdjustmentReason.ExtensionApproved, "budget:gate-4", RiskTier.Medium, Gate.GateId, "oid-alvarez")),
        ("GuardrailEventRequest", new GuardrailEventRequest(Tenant, CaseId, GuardrailEventType.InjectionSuspected, "g-1", Now, Repo)),
        ("GuardrailVerdict", new GuardrailVerdict(true, PauseLevel.K2, new KillSwitchScope(KillSwitchScopeKind.Repo, Repo.FullName()))),
        ("SweepRequest", new SweepRequest(Now, TimeSpan.FromMinutes(30), TimeSpan.FromDays(1))),
        ("SweepResult", new SweepResult([new SweepItem("case/AD-2026-004211", CaseId, SweepFinding.Stalled, CaseStateName.Verifying, Now)])),
        ("PhiSweepRequest", new PhiSweepRequest(Tenant, Now.AddDays(-1), Now)),
        ("PhiSweepResult", new PhiSweepResult(1200, 0, [], false)),
        ("RetentionRequest", new RetentionRequest(Tenant, Now, true)),
        ("RetentionReport", new RetentionReport(14, 3, 2, ["autodev/AD-2026-001001/v1"], [])),
        ("ProbeRequest", new ProbeRequest(ChatPlatform.Teams, "probe-1", Now)),
        ("ProbeResult", new ProbeResult(true, "AD-2026-004999", TimeSpan.FromSeconds(4))),
        ("OutcomeSweepRequest", new OutcomeSweepRequest(Tenant, Now)),
        ("OutcomeSweepResult", new OutcomeSweepResult(80, 1, Ref(ArtifactTypes.OutcomeMetrics))),
        ("LedgerAnchorRequest", new LedgerAnchorRequest(Tenant, Now)),
        ("LedgerAnchorResult", new LedgerAnchorResult(true, 42, Sha)),
        ("LedgerVerifyRequest", new LedgerVerifyRequest(Tenant)),
    ];
}
