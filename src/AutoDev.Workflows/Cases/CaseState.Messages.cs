using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;

namespace AutoDev.Workflows.Cases;

public sealed partial record CaseState
{
    /// <summary>Adds a verified inbound message; a redelivery of a seen inbox ID changes nothing.</summary>
    public CaseState WithPendingMessage(InboundMessage message)
    {
        if (Data.SeenInboxIds.Contains(message.InboxId) || Data.IntakeMessages.Any(m => m.InboxId == message.InboxId)) return this;
        IReadOnlyList<string> seen = [.. Data.SeenInboxIds.Append(message.InboxId).TakeLast(CaseLimits.SeenInboxIdsKept)];
        return Set(d => d with { PendingMessages = [.. d.PendingMessages, message], SeenInboxIds = seen });
    }

    /// <summary>
    /// True for the message that started the case: a <c>FirstMessage</c>, or any message carrying the start's inbox ID (a
    /// thread reply that arrives as the update-with-start of a new case is that case's root).
    /// </summary>
    public bool IsStartMessage(InboundMessage message) =>
        message.Kind == InboundMessageKind.FirstMessage || message.InboxId == Start.InboxRef.InboxId;

    /// <summary>
    /// True when <paramref name="message"/> is the dispatcher's start message of this <c>CaseStart</c>: the same inbox ref
    /// (ID, blob and body hash) from the requester. Once its envelope verifies it vouches for the dispatcher-written start
    /// (review finding SEC-1).
    /// </summary>
    public bool VouchesForStart(InboundMessage message) => IsStartMessage(message)
        && message.InboxRef.InboxId == Start.InboxRef.InboxId && message.InboxRef.BlobRef == Start.InboxRef.BlobRef
        && message.InboxRef.BodySha256 == Start.InboxRef.BodySha256 && message.SenderOid == Start.RequesterOid;

    /// <summary>
    /// A message whose envelope verified: queued like any message, and when it is the start message the case may leave
    /// Received (<see cref="CaseSnapshot.StartVerified"/>).
    /// </summary>
    public CaseState WithVerifiedMessage(InboundMessage message) =>
        (VouchesForStart(message) && !Data.StartVerified ? Set(d => d with { StartVerified = true }) : this).WithPendingMessage(message);

    /// <summary>Removes a consumed message (forwarded to a clarification gate, or kept in the thread as context).</summary>
    public CaseState WithMessageConsumed(string inboxId) =>
        Set(d => d with { PendingMessages = [.. d.PendingMessages.Where(m => m.InboxId != inboxId)] });

    /// <summary>A verified PR webhook hint; <c>FetchPrState</c> decides what happened (Section 10.4).</summary>
    public CaseState WithHint(PrEvent e)
    {
        if (Data.Pr is { } pr && (pr.Number != e.PrNumber || pr.Repo != e.Repo)) return this;
        return e.Kind == PrEventKind.ReviseCommand && e.CommentId is { } comment
            ? Set(d => d with { PrHint = true, ReviseCommentId = comment, ReviseRequestedBy = e.SenderLogin }) with { ReviseRetryAt = null }
            : Set(d => d with { PrHint = true });
    }

    /// <summary>
    /// A verified CI webhook hint. Runs of fork PRs carry no PR number (0, "unknown"): the dispatcher routed them by the
    /// case's branch, so they count when the repo is the PR's base repo or its fork, and <c>FetchPrState</c> decides
    /// (review finding FUNC-2).
    /// </summary>
    public CaseState WithHint(CiEvent e)
    {
        if (Data.Pr is not { } pr) return Set(d => d with { PrHint = true });
        bool samePr = e.PrNumber == 0
            ? e.Repo == pr.Repo || (pr.HeadOwner is { } fork && e.Repo == new RepoId(fork, pr.Repo.Name))
            : e.PrNumber == pr.Number && e.Repo == pr.Repo;
        return samePr ? Set(d => d with { PrHint = true }) : this;
    }

    /// <summary>A verified lease grant for the lease this case requested.</summary>
    public CaseState WithLease(RepoLease lease) =>
        lease.LeaseId == Data.LeaseRequestedId && lease.CaseWorkflowId == WorkflowId
            ? Set(d => d with { Lease = lease, LeaseRequestedId = null })
            : this;

    /// <summary>The coordinator expired or revoked the held lease: the running child stops and the lease is re-acquired.</summary>
    public CaseState WithLeaseLost(string leaseId)
    {
        if (Data.Lease?.LeaseId != leaseId) return this;
        CaseState lost = Set(d => d with { Lease = null });
        return Name.RenewsLease() && Interrupt == InterruptReason.None ? lost with { Interrupt = InterruptReason.LeaseLost } : lost;
    }

    /// <summary>A verified kill-switch or operator pause (K1 only queues new cases, so it changes nothing here).</summary>
    public CaseState WithPause(PauseCommand command, DateTimeOffset now)
    {
        if (IsTerminal || command.Level == PauseLevel.K1 || !PauseApplies(command)) return this;
        if (Paused && Data.PauseCommandId == command.CommandId) return this;
        CaseStateName prior = OnHold ? Data.PriorState ?? Name : Name;
        return (Set(d => d with { PriorState = prior, PauseLevel = command.Level, PauseCommandId = command.CommandId }) with
            {
                Interrupt = Interrupt == InterruptReason.None ? InterruptReason.Pause : Interrupt,
            })
            .Go(CaseStateName.Paused, $"signal:Pause:{command.Level}", now)
            .Emit(CaseAction.Thread(ThreadMessageKind.Paused, $"paused:{command.CommandId}", command.ReasonCode));
    }

    /// <summary>An accepted <c>Resume</c> (validator: <c>ResumeRules</c>): back to the prior state, re-running its phase.</summary>
    public CaseState Resumed(ResumeRequest request, DateTimeOffset now) => !Paused ? this
        : ResumeInto(Data.PriorState ?? CaseStateName.Received, "resume", "update:Resume", now)
            .Emit(CaseAction.Thread(ThreadMessageKind.Resumed, $"resumed:{request.PauseCommandId}"));

    /// <summary>An unsigned wake-up hint; the case re-checks control state before acting on it.</summary>
    public CaseState WithNudge(Nudge nudge) => IsTerminal ? this : Set(d => d with { PendingNudge = nudge.Reason });

    /// <summary>Clears the nudge after it was handled.</summary>
    public CaseState WithNudgeHandled() => Set(d => d with { PendingNudge = null });

    /// <summary>
    /// The control re-check after a <c>BreakerClosed</c> or <c>BudgetReset</c> nudge allows an automatic resume: schedule
    /// it in a jittered batch (10% every 5 min, Section 4.4). <paramref name="batch"/> comes from <c>Workflow.Random</c>.
    /// </summary>
    public CaseState WithAutoResumeScheduled(DateTimeOffset now, int batch) =>
        Set(d => d with { AutoResumeAt = now + CaseLimits.AutoResumeBatch * Math.Clamp(batch, 0, CaseLimits.AutoResumeBatches - 1), PendingNudge = null });

    /// <summary>The jittered automatic resume is due.</summary>
    public bool AutoResumeDue(DateTimeOffset now) => Name == CaseStateName.Parked && Data.AutoResumeAt is { } at && now >= at;

    /// <summary>Leaves Parked for the prior state after a breaker close or budget reset (Section 4.4).</summary>
    public CaseState AutoResumed(DateTimeOffset now) => Name != CaseStateName.Parked ? this
        : ResumeInto(Data.PriorState ?? CaseStateName.Received, "auto_resume", $"auto_resume:{Data.ParkReason}", now)
            .Emit(CaseAction.Thread(ThreadMessageKind.Resumed, Key("resumed", now)));

    /// <summary>When a parked case escalates to the case owner (1 business day after parking, Section 10.5).</summary>
    public DateTimeOffset? ParkedOverdueAt() => Name == CaseStateName.Parked && !Data.ParkedOverdueNotified && Data.ParkedAt is { } at
        ? Calendar.AddBusinessDays(at, CaseLimits.ParkedEscalateBusinessDays)
        : null;

    /// <summary>Notifies ops and the case owner that the case has been parked for a business day.</summary>
    public CaseState WithParkedOverdue(DateTimeOffset now) => Set(d => d with { ParkedOverdueNotified = true })
        .Emit(new CaseAction(CaseActionKind.OpsNotice, Key("parked-overdue", now)) { OpsNotice = OpsNoticeKind.ParkedOverdue, ReasonCode = Data.ParkErrorType });

    /// <summary>An accepted <c>RerunPhase</c>: the running child stops at a safe point and the phase re-runs (Section 4.7).</summary>
    public CaseState WithRerunRequest(RerunPhaseRequest request) => this with
    {
        PendingRerun = request,
        Interrupt = Interrupt == InterruptReason.None ? InterruptReason.Rerun : Interrupt,
    };

    /// <summary>An accepted <c>Cancel</c> or <c>TakeOver</c>.</summary>
    public CaseState WithTerminalRequest(CaseStateName terminal, string actorOid) => this with
    {
        TerminalRequest = terminal,
        TerminalActorOid = actorOid,
        Interrupt = terminal == CaseStateName.HandedOff ? InterruptReason.TakeOver : InterruptReason.Cancel,
    };

    /// <summary>
    /// An accepted <c>AdjustBudget</c> (validator: <see cref="CaseRules.AdjustBudget"/>): applies the recorded BudgetExtension
    /// gate's approved cap again, never a cap from the request. The cap only ever rises and the budget-ledger write has the
    /// gate's idempotency key, so a repeat changes nothing (review finding SEC-4).
    /// </summary>
    public CaseState WithBudgetAdjusted(DateTimeOffset now) => BudgetGate is { ApprovedCapUsd: { } cap } gate
        ? ApplyBudget(cap, gate.GateId, gate.ApproverOid, now)
        : this;

    /// <summary>The lease request was sent (signal-with-start to the coordinator).</summary>
    public CaseState WithLeaseRequested(string leaseId, DateTimeOffset now) =>
        Set(d => d with { LeaseRequestedId = leaseId, LeaseRequestedAt = d.LeaseRequestedAt ?? now, LeaseRequests = d.LeaseRequests + 1 });

    public CaseState WithoutLease() => Set(d => d with { Lease = null });

    public CaseState WithoutLeaseRequest() => Set(d => d with { LeaseRequestedId = null });

    public CaseState WithSandbox() => Set(d => d with { HasSandbox = true });

    public CaseState WithoutSandbox() => Set(d => d with { HasSandbox = false });

    public CaseState WithTrustedKeys(TrustedKeys keys) => Set(d => d with { TrustedKeys = keys });

    /// <summary>Policy version and config snapshot from <c>GetControlState</c>.</summary>
    public CaseState WithControl(ControlState control) =>
        Set(d => d with { PolicyVersion = d.PolicyVersion ?? control.PolicyVersion, ConfigSnapshot = d.ConfigSnapshot ?? control.ConfigSnapshot });

    public CaseState WithCaseCard(ChatMessageRef card) => Set(d => d with { CaseCard = card });

    public CaseState WithJira(JiraLink link) => Set(d => d with { Jira = link }).Remember(link.LinkRef);

    public CaseState WithNotificationDebt(bool debt) => Set(d => d with { NotificationDebt = debt });

    public CaseState WithActionsDone() => this with { Outbox = [] };

    /// <summary>The gate of <paramref name="spec"/> is open; a BudgetExtension gate is recorded for <c>AdjustBudget</c> (finding SEC-4).</summary>
    public CaseState WithGateOpened(GateSpec spec) =>
        (this with
        {
            OpenGateId = spec.GateId,
            OpenGateKind = spec.Kind,
            BudgetGate = spec.Kind == GateKind.BudgetExtension ? Cases.BudgetGate.Opened(spec) : BudgetGate,
        }).Set(d => d with { Counters = d.Counters with { GatesOpened = d.Counters.GatesOpened + 1 } });

    /// <summary>Base drift while the gate was open: the parent withdraws it and re-plans (Section 4.6).</summary>
    public CaseState WithGateWithdrawnForDrift(DriftResult drift) => this with { GateDrift = drift };

    /// <summary>Remembers the sandbox-holding phase so the next wait releases it.</summary>
    public CaseState WithPhaseStarted(PhaseKind phase) =>
        phase is PhaseKind.Investigate or PhaseKind.Implement or PhaseKind.Verify ? WithSandbox() : this;

    private CaseState OnInterrupted(PhaseInterrupted interrupted, DateTimeOffset now)
    {
        CaseState s = this with { Interrupt = InterruptReason.None, OpenGateId = null, OpenGateKind = null };
        switch (interrupted.Reason)
        {
            case InterruptReason.Cancel or InterruptReason.TakeOver:
                CaseStateName terminal = TerminalRequest ?? CaseStateName.Cancelled;
                CaseState closed = (s with { TerminalRequest = null })
                    .Close(terminal, $"update:{(terminal == CaseStateName.HandedOff ? "TakeOver" : "Cancel")}", now,
                        terminal == CaseStateName.HandedOff ? ThreadMessageKind.HandedOff : ThreadMessageKind.Cancelled);
                return terminal == CaseStateName.HandedOff && TerminalActorOid is { } actor && Data.Jira is not null
                    ? closed.Emit(new CaseAction(CaseActionKind.AssignJira, "jira-handoff") { AssigneeOid = actor })
                    : closed;
            case InterruptReason.LeaseLost:
                if (!Name.UsesLease() || PhaseOf(Name, Data.RevisionStep) is null) return s;
                return s.EnterRun(Name, newAttempt: false, "lease_lost", "signal:LeaseLost", now);
            default:
                // Pause already moved to the overlay; a re-run is applied by OnRerun once its guidance is ingested.
                return s;
        }
    }

    private CaseState OnRerun(RerunRequested rerun, DateTimeOffset now)
    {
        RerunPhaseRequest request = rerun.Request;
        // A Retry of a case parked while a gate was open (a fault in the drift check or in closing the gate) goes back to
        // that gate state, which opens a new gate with a new nonce; nothing is superseded (review finding WF-5).
        if (request.Mode == RerunMode.Retry && Name == CaseStateName.Parked && Data.PriorState is { } waiting && waiting.IsHumanWait())
        {
            return (this with { PendingRerun = null, OpenGateId = null, OpenGateKind = null })
                .ResumeInto(waiting, "rerun_retry", "update:RerunPhase", now);
        }
        CaseStateName target = request.Phase switch
        {
            PhaseKind.Intake => CaseStateName.Triaging,
            PhaseKind.Investigate => CaseStateName.Investigating,
            PhaseKind.Plan => CaseStateName.Planning,
            PhaseKind.Implement => CaseStateName.Implementing,
            PhaseKind.Verify => CaseStateName.Verifying,
            PhaseKind.Publish => CaseStateName.Publishing,
            _ => throw new ArgumentOutOfRangeException(nameof(rerun), request.Phase, "Learning is not re-run"),
        };
        IReadOnlyList<string> superseded = [.. DownstreamTypes(request.Phase).Select(Latest).OfType<ArtifactRef>().Select(a => a.Id)];
        bool retryOnly = request.Mode == RerunMode.Retry && request.Phase != PhaseKind.Plan;
        CaseState s = Set(d => d with
            {
                PriorState = null, ParkReason = null, ParkErrorType = null, ParkedAt = null, AutoResumeAt = null, PendingNudge = null,
                Repo = request.Mode == RerunMode.Rebase ? request.NewPin ?? d.Repo : d.Repo,
                ConfigSnapshot = request.ConfigOverride ?? d.ConfigSnapshot,
                GuidanceRef = rerun.GuidanceRef ?? d.GuidanceRef,
            }) with { PendingRerun = null, Interrupt = InterruptReason.None, OpenGateId = null, OpenGateKind = null };
        if (superseded.Count > 0)
        {
            s = s.Emit(new CaseAction(CaseActionKind.Supersede, $"rerun:{request.Phase.Slug()}:{now.ToUnixTimeMilliseconds()}")
                { ArtifactIds = superseded, ReasonCode = request.ReasonCode });
        }
        // Retry from Parked is an infrastructure re-run (.r{m}); override and rebase start a new attempt.
        return s.EnterRun(target, newAttempt: !retryOnly, $"rerun_{request.Mode.ToString().ToLowerInvariant()}", "update:RerunPhase", now);
    }
}
