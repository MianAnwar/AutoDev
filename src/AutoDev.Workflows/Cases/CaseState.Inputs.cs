using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Coordination;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Phases;

namespace AutoDev.Workflows.Cases;

public sealed partial record CaseState
{
    /// <summary>
    /// The <see cref="PhaseInput"/> of the next run of <paramref name="phase"/> (Section 4.7): sha256-addressed inputs, the
    /// config snapshot, the pin, the budget with its soft deadline, and the reason. Intake gets its messages as inbox refs
    /// in the parameters and stores them itself.
    /// </summary>
    public PhaseInput PhaseInput(PhaseKind phase)
    {
        ArtifactRef config = Data.ConfigSnapshot ?? throw new InvalidOperationException("The config snapshot is not loaded");
        IReadOnlyList<ArtifactRef> inputs = [.. InputsFor(phase)];
        Effort? effort = phase == PhaseKind.Implement ? AgentCatalog.Get(AgentKind.Implementer).EffortForAttempt(Math.Max(1, Data.BoundAttempts)) : null;
        return new PhaseInput(Tenant, CaseId, Start.ReceivedAt, phase, Attempt(phase), inputs, config,
            phase == PhaseKind.Intake ? null : Data.Repo,
            PhaseBudget.For(phase, Data.CaseCapUsd, Data.SpentUsd, effort),
            RunReason, Parameters(phase), InfraRerun(phase));
    }

    /// <summary>The artifact scope of the current run of <paramref name="phase"/>.</summary>
    public ArtifactScope ScopeFor(PhaseKind phase) => ArtifactScope.ForPhase(Tenant, CaseId, Start.ReceivedAt, phase, AttemptLabel(phase));

    /// <summary>The artifact scope of gate <paramref name="gateNumber"/>.</summary>
    public ArtifactScope GateScope(int gateNumber) => ArtifactScope.ForGate(Tenant, CaseId, Start.ReceivedAt, gateNumber);

    /// <summary>The artifact scope of the current review round.</summary>
    public ArtifactScope ReviewScope() => ArtifactScope.ForReview(Tenant, CaseId, Start.ReceivedAt, Data.Counters.RevisionRounds + 1);

    private IEnumerable<ArtifactRef> InputsFor(PhaseKind phase)
    {
        string[] types = phase switch
        {
            PhaseKind.Intake => [],
            PhaseKind.Investigate => [ArtifactTypes.IntakeCaseBrief, ArtifactTypes.PolicyRouting, ArtifactTypes.IntakeSafetyFlags],
            PhaseKind.Plan =>
            [
                ArtifactTypes.IntakeCaseBrief, ArtifactTypes.PolicyRouting, ArtifactTypes.RepoMap, ArtifactTypes.InvestigationReport,
                ArtifactTypes.InvestigationValidation, ArtifactTypes.ImpactAnalysis, ArtifactTypes.ReproPatch, ArtifactTypes.ReproResult,
                ArtifactTypes.DiagnosisReport, ArtifactTypes.PlanOptions, ArtifactTypes.PlanCritique, ArtifactTypes.IntakeQuarantine,
            ],
            PhaseKind.Implement =>
            [
                ArtifactTypes.PlanOptions, ArtifactTypes.DiagnosisReport, ArtifactTypes.ImpactAnalysis, ArtifactTypes.InvestigationReport,
                ArtifactTypes.ReproPatch, ArtifactTypes.RepoMap, ArtifactTypes.ImplChangeset,
            ],
            PhaseKind.Verify =>
            [
                ArtifactTypes.ImplChangeset, ArtifactTypes.PlanOptions, ArtifactTypes.ReproPatch, ArtifactTypes.DiagnosisReport,
                ArtifactTypes.ImpactAnalysis,
            ],
            PhaseKind.Publish =>
            [
                ArtifactTypes.ImplChangeset, ArtifactTypes.PlanOptions, ArtifactTypes.VerifyReport, ArtifactTypes.ReviewFindings,
                ArtifactTypes.IntakeCaseBrief, ArtifactTypes.DiagnosisReport, ArtifactTypes.ImpactAnalysis, ArtifactTypes.ReproResult,
                ArtifactTypes.PrNarrative,
            ],
            PhaseKind.Learn => [],
            _ => [],
        };
        IEnumerable<ArtifactRef> found = phase == PhaseKind.Learn
            // Retrospective inputs exclude quarantined and restricted material (S4-34).
            ? Data.LatestArtifacts.Values.Where(a => a.Type is not ArtifactTypes.IntakeQuarantine and not ArtifactTypes.ChatRawEvent)
                .OrderBy(a => a.Type, StringComparer.Ordinal)
            : types.Select(Latest).OfType<ArtifactRef>();
        if (phase is PhaseKind.Investigate or PhaseKind.Plan && Data.GuidanceRef is { } guidance) found = found.Append(guidance);
        if (phase == PhaseKind.Implement) found = found.Concat(Data.Feedback);
        return found;
    }

    private PhaseParameters Parameters(PhaseKind phase) => new()
    {
        Mode = Data.Mode,
        Kind = Data.Kind,
        SecuritySensitive = Data.SecuritySensitive,
        Autonomy = Data.Autonomy,
        Routing = Data.Routing,
        InjectionFlagged = Data.InjectionFlagged,
        PlanVersion = Data.PlanVersion,
        PlanSha256 = Data.PlanSha256,
        ApprovedOptionId = Data.ApprovedOptionId ?? Data.RecommendedOptionId,
        ApprovedTier = Data.ApprovedTier,
        ApprovedScope = Data.ScopePaths,
        NewFiles = Data.NewFiles,
        PlannedDependencies = Data.PlannedDependencies,
        ApproverOids = Data.ApproverOids,
        RequesterOid = Start.RequesterOid,
        CaseOwnerOid = CaseOwnerOid,
        IsRevision = Name == CaseStateName.Revising,
        RevisionRound = Data.Counters.RevisionRounds,
        ExistingPr = Data.Pr,
        Lease = Data.Lease,
        TerminalState = phase == PhaseKind.Learn ? Name : null,
        InboxRefs = phase == PhaseKind.Intake ? Data.IntakeMessages : [],
        Channel = Start.Channel,
        Synthetic = Start.Synthetic,
    };

    /// <summary>
    /// The lease request for the scope paths (lease ID <c>{caseId}:{n}</c>). A revision round asks for the PR's scope
    /// paths, which are the approved scope (Section 4.4).
    /// </summary>
    public LeaseRequest LeaseRequest(DateTimeOffset now)
    {
        RepoId repo = RepoId() ?? throw new InvalidOperationException("No repo to lease");
        IReadOnlyList<string> paths = [.. Data.ScopePaths.Concat(Data.NewFiles).Distinct(StringComparer.Ordinal)];
        return new LeaseRequest(WorkflowIds.RepoCoordinator(repo), repo, WorkflowId,
            IdempotencyKeys.LeaseId(CaseId, Data.LeaseRequests + 1), paths, now);
    }

    /// <summary>The decisions each gate kind accepts (Sections 2.3 and 4.4).</summary>
    public IReadOnlyList<DecisionKind> AllowedDecisions(GateKind kind) => kind switch
    {
        GateKind.Clarification => [DecisionKind.Answer],
        GateKind.DuplicateConfirmation => [DecisionKind.ConfirmDuplicate, DecisionKind.NotDuplicate],
        GateKind.PlanApproval => Data.SecuritySensitive
            ? [DecisionKind.Approve, DecisionKind.Reject, DecisionKind.RequestChanges, DecisionKind.DeclineImplementation]
            : [DecisionKind.Approve, DecisionKind.Reject, DecisionKind.RequestChanges],
        GateKind.ScopeChange => [DecisionKind.Approve, DecisionKind.Reject, DecisionKind.RequestChanges],
        GateKind.BudgetExtension => [DecisionKind.Approve, DecisionKind.Reject],
        GateKind.Escalation => Data.EscalatedFrom is CaseStateName.Implementing or CaseStateName.Verifying && !Data.Counters.ExtraAttemptsGranted
            ? [DecisionKind.GrantAttempts, DecisionKind.Replan, DecisionKind.TakeOver, DecisionKind.Close]
            : Data.EscalatedFrom is CaseStateName.Investigating or CaseStateName.Triaging
                ? [DecisionKind.RerunInvestigation, DecisionKind.Replan, DecisionKind.TakeOver, DecisionKind.Close]
                : [DecisionKind.Replan, DecisionKind.TakeOver, DecisionKind.Close],
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>
    /// The <c>SnapshotGateSpec</c> input (Section 4.6). The gate posts to the requester thread, or to the AppSec channel
    /// for security-sensitive cases. <paramref name="subject"/>, <paramref name="risk"/> and the plan digest are what the
    /// gate decides on; the workflow fills them per kind.
    /// </summary>
    public GateSpecRequest GateRequest(GateKind kind, int gateNumber, string nonce, DateTimeOffset now, ArtifactRef? subject,
        RiskDecision? risk, string? planSha256, ArtifactRef? overlap, BudgetRequestInfo? budget) => new()
    {
        GateId = WorkflowIds.Gate(CaseId, gateNumber),
        CaseId = CaseId,
        Tenant = Tenant,
        Kind = kind,
        Nonce = nonce,
        Channel = Data.SecuritySensitive && Data.Routing?.AppSecChannel is { } appSec ? appSec
            : Data.Mode == InvestigationMode.Shadow && Data.Routing?.ShadowChannel is { } shadow ? shadow
            : Start.Channel,
        RequesterOid = Start.RequesterOid,
        CaseOwnerOid = CaseOwnerOid,
        OpenedAt = now,
        AllowedDecisions = AllowedDecisions(kind),
        Subject = subject,
        PlanVersion = Data.PlanVersion,
        PlanSha256 = planSha256 ?? Data.PlanSha256,
        BaseSha = Data.Repo?.BaseSha,
        Risk = risk ?? Data.Risk,
        Repo = RepoId(),
        ScopePaths = kind == GateKind.ScopeChange ? Data.RequestedScopePaths : Data.ScopePaths,
        SecuritySensitive = Data.SecuritySensitive,
        CaseKind = Data.Kind,
        PriorApproverOids = kind == GateKind.ScopeChange ? Data.ApproverOids : [],
        Budget = budget,
        OverlapRef = overlap,
        QuarantineRef = kind == GateKind.PlanApproval ? Latest(ArtifactTypes.IntakeQuarantine) : null,
    };

    /// <summary>What a gate shows when it opens: questions, duplicate verdict, proposal, or nothing extra.</summary>
    public ArtifactRef? GateSubject(GateKind kind) => kind switch
    {
        GateKind.Clarification => Latest(ArtifactTypes.IntakeQuestions),
        GateKind.DuplicateConfirmation => Latest(ArtifactTypes.IntakeDuplicateVerdict),
        GateKind.PlanApproval => Latest(ArtifactTypes.ProposalPackage),
        _ => null,
    };

    /// <summary>The escalation package input: partial artifacts of the escalated work.</summary>
    public EscalationPackageRequest EscalationPackage(int gateNumber) => new(GateScope(gateNumber), Data.EscalatedFrom ?? Name,
        Data.EscalationReason ?? "escalated", [.. Data.LatestArtifacts.Values.Where(a => a.Type is not ArtifactTypes.IntakeQuarantine and not ArtifactTypes.ChatRawEvent)
            .OrderBy(a => a.Type, StringComparer.Ordinal)], Data.SpentUsd);

    /// <summary>The risk evaluation of a scope delta: the approved scope plus the requested paths (Section 8.4).</summary>
    public RiskPolicyRequest ScopeDeltaRisk(int gateNumber) => new(GateScope(gateNumber), RiskSubject.Plan,
        Latest(ArtifactTypes.PlanOptions) ?? throw new InvalidOperationException("No plan options"),
        Data.Repo ?? throw new InvalidOperationException("No repo pin"), Data.Kind ?? CaseKind.Bug, Data.ApprovedOptionId,
        Data.InjectionFlagged, Data.ApprovedTier, [.. Data.ScopePaths.Concat(Data.RequestedScopePaths).Distinct(StringComparer.Ordinal)]);

    /// <summary>The delta proposal of a ScopeChange gate, rendered over the new risk decision.</summary>
    public RenderProposalRequest ScopeDeltaProposal(int gateNumber, RiskDecision risk) => new(GateScope(gateNumber), Data.PlanVersion,
        Latest(ArtifactTypes.PlanOptions)!, Latest(ArtifactTypes.PlanCritique) ?? Latest(ArtifactTypes.PlanOptions)!, risk.Ref, Start.Platform,
        Data.EstimateUsd, Data.SecuritySensitive, Latest(ArtifactTypes.DiagnosisReport), Latest(ArtifactTypes.ImpactAnalysis),
        Latest(ArtifactTypes.ReproResult), Latest(ArtifactTypes.IntakeQuarantine));

    /// <summary>The planned paths that <c>FindOverlappingWork</c> checks before PlanApproval.</summary>
    public OverlapRequest OverlapRequest(int gateNumber) => new(GateScope(gateNumber), RepoId() ?? throw new InvalidOperationException("No repo"),
        [.. Data.ScopePaths.Concat(Data.NewFiles)], Latest(ArtifactTypes.IntakeCaseBrief) ?? throw new InvalidOperationException("No brief"),
        Data.Jira?.IssueKey);

    /// <summary>The <c>gate.decision</c> WORM record of a closed gate.</summary>
    public static GateDecisionRecord DecisionRecord(ArtifactScope scope, GateSpec spec, GateResult result) =>
        new(scope, spec.GateId, spec.Kind, spec.PlanVersion, spec.PlanSha256, spec.Nonce, result.Status, result.Decisions);

    /// <summary>The case card: the shadow card for L0, the AppSec card for security-sensitive cases, else the thread card.</summary>
    public CaseCard CaseCard()
    {
        (string type, ChannelRef channel) = Data.Mode == InvestigationMode.Shadow && Data.Routing?.ShadowChannel is { } shadow
            ? (CardTypes.Shadow, shadow)
            : Data.SecuritySensitive && Data.Routing?.AppSecChannel is { } appSec ? (CardTypes.Case, appSec)
            : (CardTypes.Case, Start.Channel);
        return new CaseCard(Tenant, CaseId, type, channel, Name, Data.Mode, Data.Tier, Latest(ArtifactTypes.IntakeCaseBrief),
            Latest(ArtifactTypes.ProposalPackage), Data.Pr, Data.Jira?.IssueKey, Data.SecuritySensitive,
            type == CardTypes.Case && channel == Start.Channel ? Data.CaseCard : null, Data.ParkReason, Data.SpentUsd);
    }

    /// <summary>The ledger and read-model record of the last transition.</summary>
    public CaseTransitionRecord TransitionRecord(DateTimeOffset now) => new(Tenant, CaseId, EnteredFrom, Name, LastTrigger,
        $"transition:{CaseId}:{now.ToUnixTimeMilliseconds()}:{Name}", now, ToStatus());
}
