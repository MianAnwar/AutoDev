using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using Temporalio.Exceptions;
using Temporalio.Workflows;

namespace AutoDev.Workflows.Gates;

/// <summary>
/// One human decision point (spec Sections 4.1, 4.6 and 11.3): Clarification, DuplicateConfirmation, PlanApproval,
/// ScopeChange, Escalation or BudgetExtension. Posts its own card and reminders on business time, validates every
/// decision against the snapshot taken when it opened, and closes exactly once. Pinned; its lifetime stays under 7
/// calendar days. When the parent withdraws it by requesting cancellation, it marks itself Withdrawn, updates its card
/// and returns normally.
/// </summary>
[Workflow(VersioningBehavior = Temporalio.Common.VersioningBehavior.Pinned)]
public sealed class HumanGateWorkflow
{
    private readonly List<GateDecision> _decisions = [];
    private readonly List<CardCopy> _cards = [];
    private GateSpec _spec;                                                 // Reassign replaces it (eligible set, nonce)
    private GateStatus _status = GateStatus.Open;
    private DateTimeOffset _openedAt;

    /// <summary>A <c>SubmitDecision</c> can arrive in the first activation, before the run method, so state is built here.</summary>
    [WorkflowInit]
    public HumanGateWorkflow(GateSpec spec)
    {
        _spec = spec;
        _openedAt = spec.OpenedAt;
    }

    /// <summary>Runs the gate until it closes, expires or is withdrawn.</summary>
    [WorkflowRun]
    public async Task<GateResult> RunAsync(GateSpec spec)
    {
        if (_openedAt == default) _openedAt = Workflow.UtcNow;
        try
        {
            GateCardDelivery? delivery = await BestEffortAsync(Workflow.ExecuteActivityAsync(
                (IChatActivities a) => a.PostGateCardAsync(spec), ActivityOptionsCatalog.GateCard));
            if (delivery is not null) _cards.AddRange(delivery.Copies);

            // The reminder ladder per tier, snapshotted into GateSpec.Ladder; the last rung is the expiry.
            DateTimeOffset previous = _openedAt;
            for (int index = 0; ; index++)
            {
                DateTimeOffset due = ReminderSchedule.Due(_spec, index, previous, _openedAt);
                TimeSpan wait = due - Workflow.UtcNow;
                bool closed = _status != GateStatus.Open
                    || (wait > TimeSpan.Zero && await Workflow.WaitConditionAsync(() => _status != GateStatus.Open, wait));
                if (closed) break;
                ReminderRung? rung = index < _spec.Ladder.Count ? _spec.Ladder[index] : null;
                if (rung is null || rung.IsExpiry || due >= ReminderSchedule.HardExpiry(_spec, _openedAt))
                {
                    _status = GateStatus.Expired;
                    break;
                }
                GateReminderRequest reminder = new(_spec, rung, index);
                await BestEffortAsync(Workflow.ExecuteActivityAsync((IChatActivities a) => a.PostReminderAsync(reminder), ActivityOptionsCatalog.Chat));
                previous = due;
            }
            await Workflow.WaitConditionAsync(() => Workflow.AllHandlersFinished);
        }
        catch (Exception e) when (TemporalException.IsCanceledException(e))
        {
            if (_status == GateStatus.Open) _status = GateStatus.Withdrawn;  // the parent withdrew the gate (drift, pause, cancel)
        }

        GateCardUpdate update = new(_spec, _status, _decisions.ToList(), _cards.ToList());
        await BestEffortAsync(Workflow.ExecuteActivityAsync(               // runs even after a cancellation request
            (IChatActivities a) => a.UpdateGateCardAsync(update), ActivityOptionsCatalog.ChatDetached));
        return new GateResult(_status, _decisions.ToList(), _cards.ToList());
    }

    /// <summary>Pure, read-only, no I/O: a throw rejects the Update before it reaches history.</summary>
    [WorkflowUpdateValidator(nameof(SubmitDecisionAsync))]
    public void ValidateSubmitDecision(GateDecisionRequest request) =>
        Reject(GateRules.ValidateDecision(_spec, _status, _decisions, _cards, request, Workflow.UtcNow), WorkflowMessages.Gate.SubmitDecision);

    /// <summary>Records a validated decision; quorum and roles decide whether the gate closes.</summary>
    [WorkflowUpdate(WorkflowMessages.Gate.SubmitDecision)]
    public async Task<GateStatus> SubmitDecisionAsync(GateDecisionRequest request)
    {
        VerifiedActor actor = VerifiedActorToken.Read(request.ActorToken);  // verified by the validator
        // The comment is an inbox ref; the case ingests it (IngestHumanText) before any phase reads it.
        // The roles that counted (snapshot confirmed by live roles); quorum and role slots use them (finding SEC-3).
        IReadOnlyList<ActorRole> effective = GateRules.EffectiveRoles(_spec, actor);
        _decisions.Add(new GateDecision(actor, request.Decision, request.Option, request.CommentRef, Workflow.UtcNow, request.ActorToken, request.NewCapUsd,
            effective));
        _status = GateRules.Evaluate(_spec, _decisions);
        if (_status == GateStatus.Open)
        {
            // Partial quorum: fan the "1 of 2" state out to every recorded copy (S3-20).
            GateCardUpdate update = new(_spec, _status, _decisions.ToList(), _cards.ToList());
            await BestEffortAsync(Workflow.ExecuteActivityAsync((IChatActivities a) => a.UpdateGateCardAsync(update), ActivityOptionsCatalog.ChatDetached));
        }
        return _status;
    }

    /// <summary>Requester or case owner, with a <c>VerifiedActor</c> token. (The parent withdraws by cancellation instead.)</summary>
    [WorkflowUpdateValidator(nameof(WithdrawAsync))]
    public void ValidateWithdraw(GateCommand command) =>
        Reject(GateRules.ValidateWithdraw(_spec, _status, command, Workflow.UtcNow), WorkflowMessages.Gate.Withdraw);

    /// <summary>Withdraws the gate.</summary>
    [WorkflowUpdate(WorkflowMessages.Gate.Withdraw)]
    public Task WithdrawAsync(GateCommand command)
    {
        _status = GateStatus.Withdrawn;
        return Task.CompletedTask;
    }

    /// <summary>EM or case owner: adds named CODEOWNERS and issues a new nonce, so older cards go stale.</summary>
    [WorkflowUpdateValidator(nameof(ReassignAsync))]
    public void ValidateReassign(ReassignRequest request) =>
        Reject(GateRules.ValidateReassign(_spec, _status, request, Workflow.UtcNow), WorkflowMessages.Gate.Reassign);

    /// <summary>Applies a validated reassignment, ledgers it and posts the new card.</summary>
    [WorkflowUpdate(WorkflowMessages.Gate.Reassign)]
    public async Task ReassignAsync(ReassignRequest request)
    {
        _spec = _spec.Reassigned(request.AddedCodeowners, Workflow.NewGuid());
        GateSpec spec = _spec;
        await Workflow.ExecuteActivityAsync((ILedgerActivities a) => a.RecordGateReassignedAsync(spec), ActivityOptionsCatalog.Integrations);
        GateCardDelivery? delivery = await BestEffortAsync(Workflow.ExecuteActivityAsync((IChatActivities a) => a.PostGateCardAsync(spec), ActivityOptionsCatalog.Chat));
        if (delivery is not null)
        {
            _cards.Clear();                                                 // the old nonce is stale; only new copies accept clicks
            _cards.AddRange(delivery.Copies);
        }
    }

    /// <summary>Clarification gates: an answer inbox ref forwarded by <c>CaseWorkflow</c>.</summary>
    [WorkflowSignal(WorkflowMessages.Gate.SubmitAnswer)]
    public Task SubmitAnswerAsync(InboxRef answer)
    {
        if (_status != GateStatus.Open || _spec.Kind != GateKind.Clarification) return Task.CompletedTask;
        _decisions.Add(GateDecision.Answer(answer, Workflow.UtcNow));
        _status = GateStatus.Answered;
        return Task.CompletedTask;
    }

    /// <summary>The gate's metadata.</summary>
    [WorkflowQuery(WorkflowMessages.Gate.GetGate)]
    public GateView GetGate() => new(_spec.GateId, _spec.Kind, _status, _spec.Nonce, _spec.PlanVersion, _spec.PlanSha256, _openedAt,
        _decisions.Count, _cards.ToList(), _spec.RequiresStepUp, _spec.RequiredAuthContext, _spec.OverlapAcknowledgementRequired,
        _spec.QuarantineAcknowledgementRequired, _spec.Budget);

    private static void Reject(string? reason, string update)
    {
        if (reason is null) return;
        Workflow.Logger.UpdateRejected(update, reason);
        throw new ApplicationFailureException($"Rejected: {reason}", errorType: "ValidatorRejected", nonRetryable: true);
    }

    /// <summary>Best-effort chat write (Section 10.5): exhaustion records notification debt instead of failing the gate.</summary>
    private static async Task<T?> BestEffortAsync<T>(Task<T> write) where T : class
    {
        try
        {
            return await write;
        }
        catch (ActivityFailureException e) when (!TemporalException.IsCanceledException(e))
        {
            Workflow.UpsertTypedSearchAttributes(AutoDevSearchAttributes.NotificationDebt.ValueSet(true));
            return null;
        }
    }

    private static async Task BestEffortAsync(Task write)
    {
        try
        {
            await write;
        }
        catch (ActivityFailureException e) when (!TemporalException.IsCanceledException(e))
        {
            Workflow.UpsertTypedSearchAttributes(AutoDevSearchAttributes.NotificationDebt.ValueSet(true));
        }
    }
}
