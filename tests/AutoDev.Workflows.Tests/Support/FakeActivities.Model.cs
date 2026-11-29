using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using Temporalio.Activities;

namespace AutoDev.Workflows.Tests.Support;

public sealed partial class FakeActivities
{
    // GitHub
    public Task<PrState> FetchPrStateAsync(PrRef pr) => Task.FromResult(Done(nameof(FetchPrStateAsync), pr,
        new PrState(pr, scenario.PrLifecycle, true, "c91f3e7", "7c1e9a4", "etag-1", false, scenario.Ci, scenario.CiRunId, Now)));
    public Task<CommitResult> CreateBranchAndCommitAsync(CommitRequest request) =>
        Task.FromResult(Done(nameof(CreateBranchAndCommitAsync), request, new CommitResult(request.Branch, "c91f3e7", "tree-1", false)));
    public Task<PrRef> OpenDraftPullRequestAsync(OpenPrRequest request) => Task.FromResult(Done(nameof(OpenDraftPullRequestAsync), request,
        new PrRef(request.Target, 1488, request.HeadOwner, request.HeadBranch)));
    public Task UpdatePullRequestAsync(PrUpdateRequest request) => Void(nameof(UpdatePullRequestAsync), request);
    public Task<ReviewerResult> RequestReviewersAsync(ReviewerRequest request) =>
        Hooked(nameof(RequestReviewersAsync), request, () => new ReviewerResult(true, ReviewerFallback.None));
    public Task<PrCommentRef> PostPrCommentAsync(PrCommentRequest request) => Task.FromResult(Done(nameof(PostPrCommentAsync), request, new PrCommentRef(1, false)));
    public Task AddPrLabelsAsync(PrLabelRequest request) => Void(nameof(AddPrLabelsAsync), request);
    public Task<PrCommentRef> RequestCiRerunAsync(CiRerunRequest request) => Task.FromResult(Done(nameof(RequestCiRerunAsync), request, new PrCommentRef(2, false)));

    // LLM steps: each step writes its Section 5.2 output types.
    public Task<LlmStepResult> RunLlmStepAsync(LlmStepInput input)
    {
        if (scenario.StepFault?.Invoke(input.Step) is { } fault) throw fault;
        ArtifactRef? output = null;
        var secondary = new List<ArtifactRef>();
        switch (input.Step)
        {
            case LlmStepIds.ContentSafetyScreen:
                output = NewRef(ArtifactTypes.IntakeSafetyFlags);
                // As the step processor does (finding HYG-4): one intake.screened per redacted input, quarantined spans removed.
                secondary.AddRange(input.Inputs.Select(_ => NewRef(ArtifactTypes.IntakeScreened)));
                break;
            case LlmStepIds.IntakeTriage:
                bool clarify = input.Attempt <= scenario.ClarifyRounds;
                output = NewRef(clarify ? ArtifactTypes.IntakeQuestions : ArtifactTypes.IntakeCaseBrief);
                break;
            case LlmStepIds.RetrospectiveAnalyst:
                output = NewRef(ArtifactTypes.LearningRetro);
                secondary.Add(NewRef(ArtifactTypes.EvalCandidate));
                break;
            default:
                output = NewRef(LlmStepCatalog.Get(input.Step).OutputTypes[0]);
                break;
        }
        return Task.FromResult(Done(nameof(RunLlmStepAsync), input, new LlmStepResult(LlmStepStatus.Ok, output, secondary, 0.25m, 1000)));
    }

    public Task<ArtifactFacts> ReadArtifactFactsAsync(ArtifactFactsRequest request)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        IReadOnlyList<string> scope = [];
        switch (request.Artifact.Type)
        {
            case ArtifactTypes.IntakeCaseBrief:
                values[FactKeys.Kind] = scenario.Kind;
                break;
            case ArtifactTypes.IntakeDuplicateVerdict when scenario.DuplicateConfidence is { } confidence:
                values[FactKeys.DuplicateOf] = "AD-2026-004100";
                values[FactKeys.Confidence] = confidence.ToString(System.Globalization.CultureInfo.InvariantCulture);
                break;
            case ArtifactTypes.PlanCritique:
                values[FactKeys.Blocking] = scenario.BlockingCritiques-- > 0 ? "true" : "false";
                break;
            case ArtifactTypes.ReviewFindings:
                values[FactKeys.Blocking] = "false";
                break;
            case ArtifactTypes.PlanOptions:
                values[FactKeys.RecommendedOption] = "A";
                values[FactKeys.EstimateUsd] = "4.5";
                values[FactKeys.EstimatedLines] = "50";
                scope = TestData.Scope;
                break;
            case ArtifactTypes.CiTriage:
                values[FactKeys.CiClass] = scenario.CiClass;
                break;
        }
        return Task.FromResult(Done(nameof(ReadArtifactFactsAsync), request, new ArtifactFacts(values, scope, [], [])));
    }

    // Agents
    public Task<AgentRunResult> RunInvestigatorAgentAsync(AgentRunInput input) =>
        Task.FromResult(Done(nameof(RunInvestigatorAgentAsync), input, Explored(ArtifactTypes.InvestigationReport)));
    public Task<AgentRunResult> RunImpactAnalystAgentAsync(AgentRunInput input) =>
        Task.FromResult(Done(nameof(RunImpactAnalystAgentAsync), input, Explored(ArtifactTypes.ImpactAnalysis)));
    public Task<AgentRunResult> RunReproducerAgentAsync(AgentRunInput input) => Task.FromResult(Done(nameof(RunReproducerAgentAsync), input,
        Explored(ArtifactTypes.ReproPatch) with { ReproTestNames = ["Timekeeping.Tests.ShiftWindowTests.Overnight_shift_spans_midnight"] }));

    private AgentRunResult Explored(string type) => new()
    {
        Status = AgentRunStatus.Completed, OutputRef = NewRef(type), TranscriptRef = NewRef(ArtifactTypes.AgentTranscript), CostUsd = scenario.ExploreCostUsd,
    };

    public async Task<AgentRunResult> RunImplementerAgentAsync(AgentRunInput input)
    {
        Record(nameof(RunImplementerAgentAsync), input);
        int run = Interlocked.Increment(ref _implementerRuns);
        if (run == 1 && scenario.BlockFirstImplementer is { } block) await block.Task;
        if (scenario.ImplementerFault?.Invoke(run) is { } fault) throw fault;
        AgentRunStatus status = scenario.Implementer.TryDequeue(out AgentRunStatus next) ? next : AgentRunStatus.Completed;
        ArtifactRef[] segments = [NewRef(ArtifactTypes.AgentTranscript), NewRef(ArtifactTypes.AgentTranscript)];
        return new AgentRunResult
        {
            Status = status,
            ResultRef = NewRef(ArtifactTypes.ImplResult),
            TranscriptRef = segments[^1],
            TranscriptSegments = segments,
            // A retried attempt re-acquired its pod (Section 5.4): the run ends on a lease bound to attempt 2.
            Sandbox = scenario.ReacquireImplementerSandbox
                ? input.Sandbox with { SandboxId = $"{input.Sandbox.SandboxId}-a2", Attempt = input.Sandbox.Attempt + 1 }
                : null,
            HandoffNotesRef = status == AgentRunStatus.BudgetExhausted ? NewRef(ArtifactTypes.AgentHandoff) : null,
            BudgetStop = status == AgentRunStatus.BudgetExhausted ? AgentBudgetStop.ToolCalls : null,
            RequestedScopePaths = status == AgentRunStatus.ScopeChangeRequested ? ["src/Timekeeping.Domain/Punches/PunchPairing.cs"] : [],
            CostUsd = 3m,
        };
    }

    // Policy
    public Task<RoutingDecision> EvaluateRoutingPolicyAsync(RoutingPolicyRequest request) => Task.FromResult(Done(nameof(EvaluateRoutingPolicyAsync), request,
        TestData.Routing(scenario.Autonomy, scenario.SecuritySensitive) with { ForkOwner = scenario.ForkOwner }));

    public Task<RiskDecision> EvaluateRiskPolicyAsync(RiskPolicyRequest request) => Task.FromResult(Done(nameof(EvaluateRiskPolicyAsync), request, new RiskDecision
    {
        Ref = NewRef(ArtifactTypes.PlanRisk),
        Tier = scenario.Tier,
        Quorum = scenario.Quorum,
        RequiredRoles = scenario.RequiredRoles,
        RoleSlots = scenario.RoleSlots,
        RequiresStepUp = scenario.Tier == RiskTier.High,
        CaseCapUsd = scenario.CaseCapUsd,
        DiffLineCap = 400,
        DiffLines = request.Subject == RiskSubject.Changeset ? 50 : 0,
        ApprovalValidity = scenario.Tier == RiskTier.High ? TimeSpan.FromDays(3) : TimeSpan.FromDays(7),
        PolicyVersion = "policy@2026.11.1",
        PolicyDecisionId = $"pd-{_refs}",
    }));

    public Task<ApproverSnapshot> SnapshotEligibleApproversAsync(ApproverSnapshotRequest request) =>
        Task.FromResult(Done(nameof(SnapshotEligibleApproversAsync), request, new ApproverSnapshot(scenario.Approvers.ToDictionary(), TestData.EngineeringManager, "policy@2026.11.1")));

    /// <summary>The Section 8.4 snapshot: eligible approvers, roles, quorum, the business-time ladder per kind, keys and calendar.</summary>
    public Task<GateSpec> SnapshotGateSpecAsync(GateSpecRequest request)
    {
        GateKind kind = request.Kind;
        bool approval = kind is GateKind.PlanApproval or GateKind.ScopeChange;
        Dictionary<string, IReadOnlyList<ActorRole>> eligible = kind switch
        {
            GateKind.DuplicateConfirmation => new() { [request.RequesterOid] = [ActorRole.Requester] },
            GateKind.Escalation or GateKind.BudgetExtension => new()
            {
                [request.CaseOwnerOid] = [ActorRole.CaseOwner], [TestData.EngineeringManager] = [ActorRole.EngineeringManager],
            },
            GateKind.Clarification => [],
            _ => scenario.Approvers.ToDictionary(),
        };
        IReadOnlyList<ActorRole> required = kind switch
        {
            GateKind.DuplicateConfirmation => [ActorRole.Requester],
            GateKind.Escalation or GateKind.BudgetExtension => [ActorRole.CaseOwner, ActorRole.EngineeringManager],
            _ when approval => request.Risk?.RequiredRoles ?? scenario.RequiredRoles,
            _ => [],
        };
        TimeSpan hours(int h) => TimeSpan.FromHours(h);
        IReadOnlyList<ReminderRung> ladder = kind switch
        {
            // Clarification: reminder at 1 business day, Stale at 3 (row 10).
            GateKind.Clarification => [new(hours(8), false), new(hours(16), true)],
            GateKind.DuplicateConfirmation => [new(hours(8), true)],
            // Low and Medium: 4 business hours thread, 1 business day team channel, 2 business days EM, expiry at 5 (Section 8.4).
            _ when approval => [new(hours(4), false), new(hours(4), false, ReminderAudience.TeamChannel),
                new(hours(8), false, ReminderAudience.EngineeringManager), new(hours(24), true)],
            GateKind.BudgetExtension => [new(hours(8), false), new(hours(16), true)],
            _ => [new(hours(40), true)],
        };
        GateSpec spec = new()
        {
            GateId = request.GateId,
            CaseId = request.CaseId,
            Tenant = request.Tenant,
            Kind = kind,
            PlanVersion = request.PlanVersion,
            PlanSha256 = request.PlanSha256 ?? "",
            BaseSha = request.BaseSha ?? "",
            Nonce = request.Nonce,
            Tier = request.Risk?.Tier,
            Quorum = approval ? request.Risk?.Quorum ?? 1 : 1,
            RequiredRoles = required,
            RoleSlots = approval ? request.Risk?.RoleSlots ?? [] : [],
            Eligible = eligible,
            AllowedDecisions = request.AllowedDecisions,
            ExcludeRequester = approval,
            RequesterOid = request.RequesterOid,
            CaseOwnerOid = request.CaseOwnerOid,
            RequiresStepUp = approval && request.Risk?.RequiresStepUp == true,
            RequiredAuthContext = approval && request.Risk?.RequiresStepUp == true ? "c1" : null,
            // As SnapshotGateSpec should (findings SEC-5, SEC-7): every CODEOWNER of the scope, including one not yet eligible,
            // and the team's engineering managers.
            CodeownerOids = [TestData.Approver, TestData.BackupCodeowner],
            EngineeringManagerOids = [TestData.EngineeringManager],
            Ladder = ladder,
            TrustedKeys = scenario.Keys.Trusted,
            Calendar = BusinessCalendar.Standard(),
            Expiry = TimeSpan.FromDays(7),
            OpenedAt = request.OpenedAt,
            Channel = request.Channel,
            Subject = request.Subject,
            ScopePaths = request.ScopePaths,
            SecuritySensitive = request.SecuritySensitive,
            OverlapAcknowledgementRequired = request.OverlapRef is not null,
            QuarantineAcknowledgementRequired = request.QuarantineRef is not null,
            PriorApproverOids = request.PriorApproverOids,
            Budget = request.Budget,
        };
        return Task.FromResult(Done(nameof(SnapshotGateSpecAsync), request, spec));
    }

    // Sandbox and verification
    public Task<SandboxLease> AcquireSandboxAsync(SandboxRequest request) => Task.FromResult(Done(nameof(AcquireSandboxAsync), request,
        new SandboxLease($"sbx-{Interlocked.Increment(ref _refs)}", "https://sandboxd.invalid", request.Mode, request.RunId, request.Attempt, Now.AddHours(1), "sha256:img")));
    public Task ReleaseSandboxAsync(SandboxReleaseRequest request) => Void(nameof(ReleaseSandboxAsync), request);
    public Task<RepoPin> PinRepoAsync(PinRepoRequest request) => Task.FromResult(Done(nameof(PinRepoAsync), request, TestData.Pin(Now)));
    public Task<ArtifactRef> BuildRepoMapAsync(RepoMapRequest request) => Task.FromResult(Done(nameof(BuildRepoMapAsync), request, NewRef(ArtifactTypes.RepoMap)));
    public Task<EvidenceValidation> ValidateEvidenceAsync(EvidenceValidationRequest request) =>
        Task.FromResult(Done(nameof(ValidateEvidenceAsync), request, new EvidenceValidation(5, 0, NewRef(ArtifactTypes.InvestigationValidation))));
    public Task<ChangesetExtraction> ExtractChangesetAsync(ChangesetExtractionRequest request) =>
        Task.FromResult(Done(nameof(ExtractChangesetAsync), request, new ChangesetExtraction(NewRef(ArtifactTypes.ImplChangeset), 3, 50)));
    public Task<ReproConfirmation> ConfirmReproAsync(ReproConfirmRequest request) => Task.FromResult(Done(nameof(ConfirmReproAsync), request,
        new ReproConfirmation(ReproStatus.Reproduced, 3, 3, true, NewRef(ArtifactTypes.ReproResult))));
    public Task<VerificationResult> RunVerificationAsync(VerificationRequest request)
    {
        bool pass = !scenario.Verifications.TryDequeue(out bool next) || next;
        return Task.FromResult(Done(nameof(RunVerificationAsync), request,
            new VerificationResult(true, pass, 412, pass ? 0 : 1, true, false, 0, 0, NewRef(ArtifactTypes.VerifyReport), [])));
    }

    // Work context
    public Task<DuplicateCandidates> SearchDuplicateCandidatesAsync(DuplicateSearchRequest request) => Task.FromResult(Done(nameof(SearchDuplicateCandidatesAsync), request,
        scenario.DuplicateConfidence is null ? new DuplicateCandidates([]) : new DuplicateCandidates([new("AD-2026-004100", "case", 0.8)], NewRef(ArtifactTypes.IntakeDuplicateCandidates))));
    public Task<OverlapReport> FindOverlappingWorkAsync(OverlapRequest request) => Task.FromResult(Done(nameof(FindOverlappingWorkAsync), request, new OverlapReport(false, [])));
    public Task<ReviewComments> CollectReviewCommentsAsync(ReviewCommentsRequest request) => Hooked(nameof(CollectReviewCommentsAsync), request, () =>
        new ReviewComments(true, null, TestData.Approver, TestData.Sha("comment"), [Redacted(NewRef(ArtifactTypes.ChatRawEvent)), Redacted(NewRef(ArtifactTypes.ChatRawEvent))],
            [[TestData.Scope[0]], [TestData.Scope[1], TestData.Scope[0]]]));
    public Task<CiSummaryResult> BuildCiSummaryAsync(CiSummaryRequest request) => Hooked(nameof(BuildCiSummaryAsync), request, () =>
        new CiSummaryResult(CiConclusion.Failure, 1, 2, NewRef(ArtifactTypes.CiSummary)));
    public Task<RevisionRequestResult> BuildRevisionRequestAsync(RevisionBuildRequest request) => Task.FromResult(Done(nameof(BuildRevisionRequestAsync), request,
        new RevisionRequestResult(true, null, NewRef(ArtifactTypes.RevisionRequest), request.ApprovedScope)));
}
