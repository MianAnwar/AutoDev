using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Audit;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Coordination;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using AutoDev.Contracts.Temporal;
using AutoDev.Workflows.Coordination;
using Temporalio.Activities;
using Temporalio.Client;

namespace AutoDev.Workflows.Tests.Support;

/// <summary>
/// One fake for every activity contract, registered by interface type on each task queue. Answers come from the
/// <see cref="Scenario"/>; every input and output is checked against the 256 KB payload limit (spec Section 4.2).
/// </summary>
public sealed partial class FakeActivities(Scenario scenario) :
    IArtifactActivities, IChangesetValidationActivities, IChatActivities, IControlActivities, IExploreAgentActivities, IFinOpsActivities,
    IGitHubActivities, IImplementAgentActivities, IIngestActivities, IJiraActivities, ILedgerActivities, ILlmStepActivities, IOpsActivities,
    IPolicyActivities, IRepoActivities, ISandboxActivities, IVerifyActivities, IWorkContextActivities, IArtifactFactsActivities
{
    private int _implementerRuns;
    private int _refs;

    /// <summary>Every activity interface, for worker registration by interface type.</summary>
    public static IReadOnlyDictionary<string, Type[]> ByQueue { get; } = new Dictionary<string, Type[]>
    {
        [TaskQueues.Integrations] =
        [
            typeof(IArtifactActivities), typeof(IChatActivities), typeof(IControlActivities), typeof(IIngestActivities), typeof(IJiraActivities),
            typeof(ILedgerActivities), typeof(IOpsActivities), typeof(IPolicyActivities), typeof(IRepoActivities), typeof(IWorkContextActivities),
            typeof(IArtifactFactsActivities),
        ],
        [TaskQueues.GitHubWrite] = [typeof(IGitHubActivities)],
        [TaskQueues.Llm] = [typeof(ILlmStepActivities)],
        [TaskQueues.AgentsExplore] = [typeof(IExploreAgentActivities)],
        [TaskQueues.AgentsImplement] = [typeof(IImplementAgentActivities)],
        [TaskQueues.Sandbox] = [typeof(ISandboxActivities)],
        [TaskQueues.Verify] = [typeof(IVerifyActivities), typeof(IChangesetValidationActivities)],
        [TaskQueues.FinOps] = [typeof(IFinOpsActivities)],
    };

    private static DateTimeOffset Now => ActivityExecutionContext.Current.Info.StartedTime;

    private T Done<T>(string activity, object? input, T output)
    {
        Record(activity, input);
        PayloadGuard.EnsureWithinLimit(output);
        return output;
    }

    private Task Void(string activity, object? input)
    {
        Record(activity, input);
        return Task.CompletedTask;
    }

    /// <summary>Records the call, then runs the scenario's block and fault hooks for <paramref name="activity"/>.</summary>
    private async Task<T> Hooked<T>(string activity, object? input, Func<T> output)
    {
        Record(activity, input);
        await scenario.BeforeAsync(activity, ActivityExecutionContext.Current.CancellationToken);
        T result = output();
        PayloadGuard.EnsureWithinLimit(result);
        return result;
    }

    private void Record(string activity, object? input)
    {
        PayloadGuard.EnsureWithinLimit(input);
        string workflowId = ActivityExecutionContext.Current.Info.WorkflowId ?? "";
        scenario.Calls.Enqueue((activity, workflowId, input));
        scenario.WorkflowIds.TryAdd(workflowId, 0);
    }

    private ArtifactRef NewRef(string type) => TestData.Ref(type, $"{type}-{Interlocked.Increment(ref _refs)}");

    // Artifacts
    public Task<ArtifactRef> WriteManifestAsync(AttemptManifestRequest request) => Task.FromResult(Done(nameof(WriteManifestAsync), request, NewRef(ArtifactTypes.CaseManifest)));
    public Task<ArtifactRef> WriteGateDecisionAsync(GateDecisionRecord record) => Hooked(nameof(WriteGateDecisionAsync), record, () => NewRef(ArtifactTypes.GateDecision));
    public Task<ArtifactRef> BuildEscalationPackageAsync(EscalationPackageRequest request) =>
        Task.FromResult(Done(nameof(BuildEscalationPackageAsync), request, NewRef(ArtifactTypes.EscalationPackage)));
    public Task MarkSupersededAsync(SupersedeRequest request) => Void(nameof(MarkSupersededAsync), request);
    public Task<ArtifactRef> RenderProvenanceAsync(ProvenanceRequest request) =>
        Task.FromResult(Done(nameof(RenderProvenanceAsync), request, NewRef(ArtifactTypes.PrProvenance)));

    public Task<ChangesetValidation> ValidateChangesetAsync(ChangesetValidationRequest request) =>
        Task.FromResult(Done(nameof(ValidateChangesetAsync), request, new ChangesetValidation(true, [], 3, 50, NewRef(ArtifactTypes.VerifyReport))));

    // Chat
    public Task<ChatMessageRef> PostCaseCardAsync(CaseCard card) => Hooked(nameof(PostCaseCardAsync), card, () => Message(card.Channel));
    public Task<ChatMessageRef> UpdateCaseCardAsync(CaseCard card) => Task.FromResult(Done(nameof(UpdateCaseCardAsync), card, Message(card.Channel)));
    public Task<ChatMessageRef> PostThreadMessageAsync(ThreadMessageRequest request) => Task.FromResult(Done(nameof(PostThreadMessageAsync), request, Message(request.Channel)));
    public Task<GateCardDelivery> PostGateCardAsync(GateSpec spec) => Task.FromResult(Done(nameof(PostGateCardAsync), spec,
        new GateCardDelivery([new CardCopy(spec.Channel.Platform, spec.Channel.Channel, $"ts-{spec.Nonce}")])));
    public Task<ChatMessageRef> PostReminderAsync(GateReminderRequest request)
    {
        scenario.Reminders.Enqueue((Now, request));
        return Task.FromResult(Done(nameof(PostReminderAsync), request, Message(request.Spec.Channel)));
    }
    public Task UpdateGateCardAsync(GateCardUpdate update) => Void(nameof(UpdateGateCardAsync), update);
    public Task<ChatMessageRef> PostPrivateNoticeAsync(PrivateNoticeRequest request) => Task.FromResult(Done(nameof(PostPrivateNoticeAsync), request, Message(request.Channel)));
    public Task<ChatMessageRef> PostDirectMessageAsync(DirectMessageRequest request) =>
        Task.FromResult(Done(nameof(PostDirectMessageAsync), request, new ChatMessageRef(request.Platform, "D0DM", "dm-1")));
    public Task<ChatMessageRef> PostOpsNoticeAsync(OpsNoticeRequest request) =>
        Task.FromResult(Done(nameof(PostOpsNoticeAsync), request, new ChatMessageRef(ChatPlatform.Slack, "C0OPS", "ops-1")));
    public Task<ProposalRendering> RenderProposalAsync(RenderProposalRequest request) => Task.FromResult(Done(nameof(RenderProposalAsync), request,
        new ProposalRendering(NewRef(ArtifactTypes.ProposalPackage), TestData.Sha($"plan-v{request.PlanVersion}-{request.RiskRef.Id}"))));

    private static ChatMessageRef Message(ChannelRef channel) => new(channel.Platform, channel.Channel, $"msg-{Guid.NewGuid():N}", channel.Thread);

    // Control
    public Task<ControlState> GetControlStateAsync(ControlStateRequest request) => Task.FromResult(Done(nameof(GetControlStateAsync), request,
        new ControlState([.. scenario.Engaged], "policy@2026.11.1", TestData.Ref(ArtifactTypes.CaseManifest, "config-snapshot"), scenario.BreakerOpen,
            TenantBudgetState.Normal, false, Now)));
    public Task<TrustedKeys> GetTrustedKeysAsync(TrustedKeysRequest request) => Task.FromResult(Done(nameof(GetTrustedKeysAsync), request, scenario.Keys.Trusted));
    public Task<CaseBudget> GetCaseBudgetAsync(CaseBudgetRequest request) => Task.FromResult(Done(nameof(GetCaseBudgetAsync), request,
        new CaseBudget(request.Tenant, request.CaseId, scenario.Tier, scenario.CaseCapUsd, scenario.CaseCapUsd, scenario.ExploreCostUsd * 2, 0)));
    public Task<CaseBudget> AdjustCaseBudgetAsync(CaseBudgetAdjustment adjustment) => Task.FromResult(Done(nameof(AdjustCaseBudgetAsync), adjustment,
        new CaseBudget(adjustment.Tenant, adjustment.CaseId, adjustment.Tier, adjustment.NewCapUsd, scenario.CaseCapUsd, 0, 0)));
    public Task<GuardrailVerdict> RecordGuardrailEventAsync(GuardrailEventRequest request) =>
        Task.FromResult(Done(nameof(RecordGuardrailEventAsync), request, new GuardrailVerdict(false)));

    // FinOps
    public Task<CostReport> FetchClaudeCostReportAsync(CostReportRequest request) =>
        Task.FromResult(Done(nameof(FetchClaudeCostReportAsync), request, new CostReport(request.Tenant, request.Day, 12.5m, CostReportSource.AnalyticsApi)));
    public Task<CostReconciliation> ReconcileCostLedgerAsync(CostReconciliationRequest request) =>
        Task.FromResult(Done(nameof(ReconcileCostLedgerAsync), request, new CostReconciliation(12.4m, 12.5m, 0.8m, false, 0)));
    public Task<KeyRotationResult> RotateClaudeApiKeyAsync(KeyRotationRequest request) =>
        Task.FromResult(Done(nameof(RotateClaudeApiKeyAsync), request, new KeyRotationResult("key-2", Now.AddDays(1), true)));

    // Ingest
    public Task<ArtifactRef> StoreRawMessageAsync(StoreRawMessageRequest request) => Task.FromResult(Done(nameof(StoreRawMessageAsync), request,
        TestData.Ref(ArtifactTypes.ChatRawEvent, $"raw-{request.Inbox.InboxId}")));
    public Task<RedactionResult> RedactAndScanAsync(RedactionRequest request) => Task.FromResult(Done(nameof(RedactAndScanAsync), request, Redacted(request.RawRef)));
    public Task<RedactionResult> IngestHumanTextAsync(IngestHumanTextRequest request) =>
        Task.FromResult(Done(nameof(IngestHumanTextAsync), request, Redacted(TestData.Ref(ArtifactTypes.ChatRawEvent, $"raw-{request.Inbox.InboxId}"))));
    public Task<DlpResult> ScanOutboundAsync(OutboundScanRequest request) =>
        Task.FromResult(Done(nameof(ScanOutboundAsync), request, new DlpResult(DlpVerdict.Clean, NewRef(ArtifactTypes.DlpResult), [])));

    private RedactionResult Redacted(ArtifactRef raw) =>
        new(raw, NewRef(ArtifactTypes.IntakeRedacted), NewRef(ArtifactTypes.IntakeRedactionReport), false, false, false, new Dictionary<string, int>());

    // Jira
    public Task<JiraLink> CreateOrLinkJiraIssueAsync(JiraIssueRequest request) => Task.FromResult(Done(nameof(CreateOrLinkJiraIssueAsync), request,
        new JiraLink("TK-2291", "https://jira.invalid/browse/TK-2291", true, NewRef(ArtifactTypes.JiraLink))));
    public Task TransitionJiraIssueAsync(JiraTransitionRequest request) => Void(nameof(TransitionJiraIssueAsync), request);
    public Task AssignJiraIssueAsync(JiraAssignRequest request) => Void(nameof(AssignJiraIssueAsync), request);
    public Task CommentJiraIssueAsync(JiraCommentRequest request) => Void(nameof(CommentJiraIssueAsync), request);
    public Task<TicketRef> OpenPrivacyTicketAsync(PrivacyTicketRequest request) => Task.FromResult(Done(nameof(OpenPrivacyTicketAsync), request, new TicketRef("PRIV-1", true)));

    // Ledger
    public Task<LedgerReceipt> AppendLedgerEventAsync(LedgerEventInput input) => Task.FromResult(Done(nameof(AppendLedgerEventAsync), input, Receipt()));
    public Task<LedgerReceipt> RecordGateReassignedAsync(GateSpec spec) => Task.FromResult(Done(nameof(RecordGateReassignedAsync), spec, Receipt()));
    public Task<LedgerReceipt> RecordCaseTransitionAsync(CaseTransitionRecord record)
    {
        scenario.Transitions.Enqueue(record);
        return Task.FromResult(Done(nameof(RecordCaseTransitionAsync), record, Receipt()));
    }

    private LedgerReceipt Receipt() => new(Interlocked.Increment(ref _refs), TestData.Sha($"ledger-{_refs}"), false);

    // Ops
    public Task<SweepResult> FindCasesNeedingAttentionAsync(SweepRequest request) => Task.FromResult(Done(nameof(FindCasesNeedingAttentionAsync), request, new SweepResult([])));
    public Task<PhiSweepResult> SweepOutboundPhiAsync(PhiSweepRequest request) => Task.FromResult(Done(nameof(SweepOutboundPhiAsync), request, new PhiSweepResult(10, 0, [], false)));
    public Task<RetentionReport> ApplyRetentionAsync(RetentionRequest request) => Task.FromResult(Done(nameof(ApplyRetentionAsync), request, new RetentionReport(1, 2, 3, [], [])));
    public Task<ProbeResult> RunSyntheticProbeAsync(ProbeRequest request) =>
        Task.FromResult(Done(nameof(RunSyntheticProbeAsync), request, new ProbeResult(true, "AD-2026-999999", TimeSpan.FromSeconds(4))));
    public Task<LedgerAnchorResult> AnchorLedgerAsync(LedgerAnchorRequest request) => Task.FromResult(Done(nameof(AnchorLedgerAsync), request, new LedgerAnchorResult(true, 10, "hash")));
    public Task<LedgerVerification> VerifyLedgerChainAsync(LedgerVerifyRequest request) =>
        Task.FromResult(Done(nameof(VerifyLedgerChainAsync), request, new LedgerVerification(true, 10, null, null, "hash")));
    public Task<OutcomeSweepResult> CollectOutcomeMetricsAsync(OutcomeSweepRequest request) =>
        Task.FromResult(Done(nameof(CollectOutcomeMetricsAsync), request, new OutcomeSweepResult(4, 0, NewRef(ArtifactTypes.OutcomeMetrics))));

    // Repo leases: the fakes drive the real RepoCoordinatorWorkflow, as the G2 activities do.
    public async Task RequestRepoLeaseAsync(LeaseRequest request)
    {
        Record(nameof(RequestRepoLeaseAsync), request);
        LeaseAcquire acquire = new(request.CaseWorkflowId, request.LeaseId, request.Paths, request.RequestedAt);
        var options = new WorkflowOptions(request.CoordinatorId, TaskQueues.Orchestration);
        options.SignalWithStart((RepoCoordinatorWorkflow wf) => wf.AcquireAsync(acquire));
        await Client.StartWorkflowAsync((RepoCoordinatorWorkflow wf) => wf.RunAsync(RepoCoordinatorState.Empty(request.Repo)), options);
        if (scenario.GrantBeforeLeaseRequestReturns) await WaitForGrantSignalAsync(request.CaseWorkflowId, request.LeaseId);
    }

    // Returns once the case's history holds the coordinator's RepoLeaseGranted signal for this lease.
    private async Task WaitForGrantSignalAsync(string caseWorkflowId, string leaseId)
    {
        CancellationToken token = ActivityExecutionContext.Current.CancellationToken;
        DateTime until = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (DateTime.UtcNow < until)
        {
            Temporalio.Common.WorkflowHistory history = await Client.GetWorkflowHandle(caseWorkflowId).FetchHistoryAsync();
            if (history.Events.Any(e => e.WorkflowExecutionSignaledEventAttributes is { SignalName: WorkflowMessages.Case.RepoLeaseGranted } signaled
                    && signaled.Input.Payloads_.Any(payload => payload.Data.ToStringUtf8().Contains(leaseId, StringComparison.Ordinal))))
                return;
            await Task.Delay(50, token);
        }
        throw new TimeoutException($"No grant signal for {leaseId}");
    }

    public async Task ReleaseRepoLeaseAsync(LeaseRelease release)
    {
        Record(nameof(ReleaseRepoLeaseAsync), release);
        await Client.GetWorkflowHandle<RepoCoordinatorWorkflow>(release.CoordinatorId).SignalAsync(wf => wf.ReleaseAsync(release));
    }

    public Task<DriftResult> CheckBaseDriftAsync(DriftCheckRequest request) =>
        Hooked(nameof(CheckBaseDriftAsync), request, () => new DriftResult(false, request.Pin.BaseSha, []));

    public Task<LeaseValidity> CheckRepoLeaseAsync(LeaseValidityRequest request) => Task.FromResult(Done(nameof(CheckRepoLeaseAsync), request, new LeaseValidity(true)));

    public async Task<RepoLease> SignLeaseGrantAsync(RepoLease grant)
    {
        Record(nameof(SignLeaseGrantAsync), grant);
        return grant with { Envelope = await scenario.Keys.SignAsync(grant, Now) };
    }

    public async Task<LeaseLost> SignLeaseLostAsync(LeaseLost lost)
    {
        Record(nameof(SignLeaseLostAsync), lost);
        return lost with { Envelope = await scenario.Keys.SignAsync(lost, Now) };
    }

    private ITemporalClient Client => scenario.Client ?? throw new InvalidOperationException("Scenario has no client");
}
