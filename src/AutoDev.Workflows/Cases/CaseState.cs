using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;

namespace AutoDev.Workflows.Cases;

/// <summary>
/// The case state machine of spec Section 4 as an immutable value. <see cref="Apply"/> is the pure transition function
/// of the Section 4.4 table with the Section 4.5 loop bounds; the Paused and Parked overlays remember the prior state.
/// Everything that survives continue-as-new lives in <see cref="Data"/> (a versioned <see cref="CaseSnapshot"/>); the
/// other members are runtime-only and are empty at every quiescent boundary.
/// </summary>
public sealed partial record CaseState
{
    /// <summary>The run input, without its snapshot.</summary>
    public required CaseStart Start { get; init; }

    /// <summary>The durable state carried across continue-as-new.</summary>
    public required CaseSnapshot Data { get; init; }

    /// <summary>Side effects emitted by the last transitions and not yet performed.</summary>
    public IReadOnlyList<CaseAction> Outbox { get; init; } = [];

    /// <summary>Why the running child or gate is being cancelled at a safe point.</summary>
    public InterruptReason Interrupt { get; init; }

    /// <summary>Cancelled or HandedOff requested by an Update.</summary>
    public CaseStateName? TerminalRequest { get; init; }

    public string? TerminalActorOid { get; init; }

    /// <summary>An accepted <c>RerunPhase</c> not yet applied.</summary>
    public RerunPhaseRequest? PendingRerun { get; init; }

    /// <summary>True when the last <see cref="Apply"/> changed the state name.</summary>
    public bool Entered { get; init; }

    /// <summary>The state before the last change (for ledger records).</summary>
    public CaseStateName EnteredFrom { get; init; }

    /// <summary>The Section 4.4 trigger of the last change as a stable code.</summary>
    public string LastTrigger { get; init; } = "case_started";

    /// <summary>The <see cref="PhaseInput.Reason"/> of the next phase run.</summary>
    public string RunReason { get; init; } = "first";

    /// <summary>The open gate's workflow ID.</summary>
    public string? OpenGateId { get; init; }

    public GateKind? OpenGateKind { get; init; }

    /// <summary>The parent withdrew the open gate after base drift; carries the drift result.</summary>
    public DriftResult? GateDrift { get; init; }

    /// <summary>The last BudgetExtension gate and its approved decision; <c>AdjustBudget</c> applies only that (finding SEC-4).</summary>
    public BudgetGate? BudgetGate { get; init; }

    /// <summary>
    /// A <c>/autodev revise</c> comment could not be read; it is read again at this time, with the next reconcile, instead of
    /// parking the case (Section 10.6, finding WF-7).
    /// </summary>
    public DateTimeOffset? ReviseRetryAt { get; init; }

    public string CaseId => Start.CaseId;
    public string Tenant => Start.Tenant;
    public string ThreadKey => Start.ThreadKey;
    public string WorkflowId => WorkflowIds.Case(Start.CaseId);
    public CaseStateName Name => Data.State;
    public bool IsTerminal => Name.IsTerminal();
    public bool OnHold => Name.IsOverlay();
    public bool Paused => Name == CaseStateName.Paused;
    public bool KeysLoaded => Data.TrustedKeys is not null;
    public TrustedKeys TrustedKeys => Data.TrustedKeys ?? TrustedKeys.Empty;
    public PauseLevel PauseLevel => Data.PauseLevel ?? PauseLevel.Operator;
    public string? PauseCommandId => Data.PauseCommandId;
    public RepoLease? Lease => Data.Lease;
    public bool HasSandbox => Data.HasSandbox;
    public bool HasOpenPr => Data.Pr is not null && !IsTerminal;
    public bool HasPendingMessage => Data.PendingMessages.Count > 0;
    public InboundMessage NextPendingMessage => Data.PendingMessages[0];
    public BusinessCalendar Calendar => Data.Calendar ?? BusinessCalendar.Standard();

    /// <summary>The owning team's on-call engineer from routing, else the triage owner.</summary>
    public string CaseOwnerOid => Data.Routing?.CaseOwnerOid ?? Data.Routing?.TriageOwnerOid ?? "";

    /// <summary>The repo coordinator ID <c>repo/{owner}/{name}</c>, when a repo is known.</summary>
    public string? CoordinatorId => RepoId() is { } repo ? WorkflowIds.RepoCoordinator(repo) : null;

    /// <summary>The repo from the pin, else from routing.</summary>
    public RepoId? RepoId() => Data.Repo?.Repo ?? Data.Routing?.Repo;

    /// <summary>True when a pause, lease loss, re-run, cancel or take-over asks the running child to stop.</summary>
    public bool InterruptRequested => Interrupt != InterruptReason.None;

    /// <summary>No child, lease or pending side effect: continue-as-new is safe here (Section 4.8).</summary>
    public bool AtQuiescentBoundary => Outbox.Count == 0 && Data.Lease is null && !Data.HasSandbox && OpenGateId is null
        && Interrupt == InterruptReason.None && PendingRerun is null && TerminalRequest is null;

    /// <summary>True when the last transition entered <paramref name="state"/>.</summary>
    public bool JustEntered(CaseStateName state) => Entered && Name == state;

    /// <summary>
    /// Builds state from the run input. <see cref="CaseStart.Snapshot"/> is honoured only when <paramref name="continued"/>
    /// (the run continued as new, <c>Workflow.Info.ContinuedRunId</c> is set): <c>CaseStart</c> is written by whoever starts
    /// the workflow, so on a fresh start a snapshot is ignored and the case starts at Received (review finding SEC-1).
    /// Trusted keys never cross runs: every run loads them with <c>GetTrustedKeys</c>.
    /// </summary>
    public static CaseState From(CaseStart start, bool continued = false)
    {
        ArgumentNullException.ThrowIfNull(start);
        CaseSnapshot? carried = continued ? start.Snapshot?.Upcast() : null;
        CaseSnapshot data = carried is not null ? carried with { TrustedKeys = null } : new CaseSnapshot
        {
            State = CaseStateName.Received,
            StateEnteredAt = start.ReceivedAt,
            IntakeMessages = [start.InboxRef],
            EligibleOids = [start.RequesterOid],
        };
        return new CaseState { Start = start with { Snapshot = null }, Data = data, EnteredFrom = data.State };
    }

    /// <summary>The snapshot carried across continue-as-new; the next run loads its own trusted keys.</summary>
    public CaseSnapshot ToSnapshot() => Data with { SchemaVersion = CaseSnapshot.CurrentSchemaVersion, TrustedKeys = null };

    /// <summary>The <c>GetStatus</c> query result (metadata only).</summary>
    public CaseStatus ToStatus()
    {
        PhaseKind? phase = PhaseOf(Name == CaseStateName.AwaitingRepoLease ? Data.LeaseTarget ?? Name : Name, Data.RevisionStep);
        return new CaseStatus
        {
            CaseId = CaseId,
            Tenant = Tenant,
            State = Name,
            PriorState = Data.PriorState,
            StateEnteredAt = Data.StateEnteredAt,
            Kind = Data.Kind,
            Mode = Data.Mode,
            Tier = Data.Tier,
            Autonomy = Data.Autonomy,
            SecuritySensitive = Data.SecuritySensitive,
            ParkReason = Data.ParkReason,
            PauseLevel = Data.PauseLevel,
            OpenGateId = OpenGateId,
            OpenGateKind = OpenGateKind,
            Pr = Data.Pr,
            JiraKey = Data.Jira?.IssueKey,
            PlanVersion = Data.PlanVersion,
            ImplementAttempt = Data.BoundAttempts,
            SpentUsd = Data.SpentUsd,
            CaseCapUsd = Data.CaseCapUsd,
            NotificationDebt = Data.NotificationDebt,
            LeaseHeld = Data.Lease is not null,
            PendingMessages = Data.PendingMessages.Count,
            ClarificationRound = Data.Counters.ClarificationRounds,
            RevisionRound = Data.Counters.RevisionRounds,
            AttemptLabel = phase is { } p ? AttemptLabel(p) : null,
        };
    }

    /// <summary>The <c>CaseWorkflow</c> result.</summary>
    public CaseOutcome Outcome => new(CaseId, Name, Data.Pr, Data.LatestArtifacts.Values.ToList(), Data.SpentUsd);

    /// <summary>The phase a state runs, or null for states that run no phase child.</summary>
    public static PhaseKind? PhaseOf(CaseStateName state, PhaseKind? revisionStep = null) => state switch
    {
        CaseStateName.Triaging => PhaseKind.Intake,
        CaseStateName.Investigating => PhaseKind.Investigate,
        CaseStateName.Planning => PhaseKind.Plan,
        CaseStateName.Implementing => PhaseKind.Implement,
        CaseStateName.Verifying => PhaseKind.Verify,
        CaseStateName.Publishing => PhaseKind.Publish,
        CaseStateName.Revising => revisionStep ?? PhaseKind.Implement,
        _ => null,
    };

    /// <summary>The current attempt (or plan version) of <paramref name="phase"/>; 1 before the first run.</summary>
    public int Attempt(PhaseKind phase) =>
        Data.PhaseAttempts.TryGetValue(phase.Slug(), out int attempt) && attempt > 0 ? attempt : 1;

    /// <summary>The infrastructure re-run counter of the current attempt.</summary>
    public int InfraRerun(PhaseKind phase) => Data.InfraReruns.TryGetValue(phase.Slug(), out int rerun) ? rerun : 0;

    /// <summary><c>a{n}</c>, <c>v{n}</c> or <c>a{k}.r{m}</c> (Section 4.2).</summary>
    public string AttemptLabel(PhaseKind phase) => WorkflowIds.AttemptLabel(phase, Attempt(phase), InfraRerun(phase));

    /// <summary>The implement and verify attempt bound: 3, or 5 after the owner granted 2 more (Section 4.5).</summary>
    public int MaxImplementAttempts => Data.Counters.ExtraAttemptsGranted ? CaseLimits.ImplementAttemptsAfterGrant : CaseLimits.ImplementAttempts;

    /// <summary>A <c>/autodev revise</c> round is still allowed.</summary>
    public bool CanRevise => Data.Counters.RevisionRounds < CaseLimits.RevisionRounds;

    /// <summary>The approval is still valid at <paramref name="now"/> (7 days Low and Medium, 3 days High).</summary>
    public bool ApprovalValidAt(DateTimeOffset now)
    {
        if (Data.ApprovedAt is not { } at) return false;
        TimeSpan validity = Data.ApprovalValidity > TimeSpan.Zero ? Data.ApprovalValidity
            : Data.ApprovedTier == RiskTier.High ? TimeSpan.FromDays(3) : TimeSpan.FromDays(7);
        return now - at <= validity;
    }

    /// <summary>
    /// The <c>pause</c> scope covers this case. Batch pauses reach every running case of the tenant, so each case applies
    /// only the ones whose scope names it (GitHub repo names compare case-insensitively).
    /// </summary>
    public bool PauseApplies(PauseCommand command) => command.Scope.Kind switch
    {
        KillSwitchScopeKind.Global => true,
        KillSwitchScopeKind.Tenant => command.Scope.Value == Tenant,
        KillSwitchScopeKind.Repo => RepoId() is { } repo && string.Equals(command.Scope.Value, repo.FullName(), StringComparison.OrdinalIgnoreCase),
        KillSwitchScopeKind.Channel => command.Scope.Value == Start.Channel.Channel || command.Scope.Value == ThreadKey,
        _ => true,                                                       // agent version or model: every running case may use it
    };

    private static IReadOnlyDictionary<string, int> With(IReadOnlyDictionary<string, int> map, string key, int value) =>
        new Dictionary<string, int>(map, StringComparer.Ordinal) { [key] = value };

    private static IReadOnlyDictionary<string, ArtifactRef> With(IReadOnlyDictionary<string, ArtifactRef> map, IEnumerable<ArtifactRef?> refs)
    {
        var copy = new Dictionary<string, ArtifactRef>(map, StringComparer.Ordinal);
        foreach (ArtifactRef? artifact in refs)
        {
            if (artifact is not null) copy[artifact.Type] = artifact;
        }
        return copy;
    }

    private ArtifactRef? Latest(string type) => Data.LatestArtifacts.TryGetValue(type, out ArtifactRef? artifact) ? artifact : null;

    private CaseState Emit(params CaseAction[] actions) => this with { Outbox = [.. Outbox, .. actions] };

    private CaseState Set(Func<CaseSnapshot, CaseSnapshot> change) => this with { Data = change(Data) };

    private CaseState Remember(params ArtifactRef?[] refs) => Set(d => d with { LatestArtifacts = With(d.LatestArtifacts, refs) });

    private CaseState Spend(decimal usd) => usd == 0 ? this : Set(d => d with { SpentUsd = d.SpentUsd + usd });

    private static string Key(string prefix, DateTimeOffset now) => $"{prefix}:{now.ToUnixTimeMilliseconds()}";
}
