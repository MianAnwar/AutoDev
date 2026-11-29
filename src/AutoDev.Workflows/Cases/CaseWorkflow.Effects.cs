using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Audit;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Coordination;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Phases;
using AutoDev.Workflows.Coordination;
using AutoDev.Workflows.Phases;
using Temporalio.Exceptions;
using Temporalio.Workflows;

namespace AutoDev.Workflows.Cases;

public sealed partial class CaseWorkflow
{
    /// <summary>Records a state change (ledger, read model, search attributes) and performs the pending side effects.</summary>
    private async Task SettleAsync()
    {
        await RecordTransitionAsync();
        await DrainOutboxAsync();
    }

    private async Task RecordTransitionAsync()
    {
        if (_s.Name == _recorded) return;
        CaseStateName from = _recorded;
        _recorded = _s.Name;
        LogTransition(from);
        Workflow.UpsertTypedSearchAttributes(
            AutoDevSearchAttributes.State.ValueSet(_s.Name.ToString()),
            AutoDevSearchAttributes.StateEnteredAt.ValueSet(_s.Data.StateEnteredAt),
            _s.Data.ParkReason is { } reason ? AutoDevSearchAttributes.ParkReason.ValueSet(reason.ToString()) : AutoDevSearchAttributes.ParkReason.ValueUnset());
        CaseTransitionRecord record = _s.TransitionRecord(Workflow.UtcNow) with { From = from };
        // TODO(spec §8.8): ledger appends are treated as best-effort here (debt, not a park), so a ledger outage cannot loop the case.
        await BestEffortAsync("RecordCaseTransition",
            Workflow.ExecuteActivityAsync((ILedgerActivities a) => a.RecordCaseTransitionAsync(record), ActivityOptionsCatalog.ArtifactIo));
    }

    private void LogTransition(CaseStateName from)
    {
        string caseId = _s.CaseId, trigger = _s.LastTrigger;
        switch (_s.Name)
        {
            case CaseStateName.Escalated: Workflow.Logger.CaseEscalated(caseId, from.ToString(), trigger); break;
            case CaseStateName.Parked: Workflow.Logger.CaseParked(caseId, from.ToString(), trigger); break;
            case CaseStateName.Paused: Workflow.Logger.CasePaused(caseId, from.ToString(), trigger); break;
            case CaseStateName.HandedOff: Workflow.Logger.CaseHandedOff(caseId, trigger); break;
            case CaseStateName.Planning when from != CaseStateName.Investigating: Workflow.Logger.CaseReplan(caseId, trigger); break;
            case var terminal when terminal.IsTerminal(): Workflow.Logger.CaseClosed(caseId, terminal.ToString(), trigger); break;
            case var resumed when from.IsOverlay(): Workflow.Logger.CaseResumed(caseId, resumed.ToString(), trigger); break;
            default: Workflow.Logger.CaseMoved(caseId, from.ToString(), _s.Name.ToString(), trigger); break;
        }
    }

    /// <summary>Performs the outbox. Card edits are coalesced into one <c>UpdateCaseCard</c> at the end.</summary>
    private async Task DrainOutboxAsync()
    {
        while (_s.Outbox.Count > 0)
        {
            IReadOnlyList<CaseAction> actions = _s.Outbox;
            _s = _s.WithActionsDone();
            bool card = false;
            foreach (CaseAction action in actions)
            {
                if (action.Kind == CaseActionKind.UpdateCard) card = true;
                else await PerformAsync(action);
            }
            if (card) await UpdateCardAsync();
        }
    }

    /// <summary>One side effect of the Section 4.4 Action column. Notification writes never park the case (Section 10.5).</summary>
    private async Task PerformAsync(CaseAction action)
    {
        string tenant = _s.Tenant, caseId = _s.CaseId;
        switch (action.Kind)
        {
            case CaseActionKind.ThreadMessage:
                ThreadMessageRequest message = new(tenant, caseId, NoticeChannel(), action.Message!.Value, action.EventKey, action.Refs, action.ReasonCode, _s.Data.Pr);
                await BestEffortAsync("PostThreadMessage", Workflow.ExecuteActivityAsync((IChatActivities a) => a.PostThreadMessageAsync(message), ActivityOptionsCatalog.Chat));
                break;
            case CaseActionKind.PostCard when action.Channel is { } channel:
                CaseCard card = _s.CaseCard() with { CardType = action.CardType ?? CardTypes.Case, Channel = channel, Existing = null };
                await BestEffortAsync("PostCaseCard", Workflow.ExecuteActivityAsync((IChatActivities a) => a.PostCaseCardAsync(card), ActivityOptionsCatalog.Chat));
                break;
            case CaseActionKind.CreateJira:
                await CreateJiraAsync();
                break;
            case CaseActionKind.TransitionJira when _s.Data.Jira is { } jira:
                JiraTransitionRequest transition = new(tenant, caseId, jira.IssueKey, action.JiraTarget!.Value, action.EventKey);
                await BestEffortAsync("TransitionJiraIssue", Workflow.ExecuteActivityAsync((IJiraActivities a) => a.TransitionJiraIssueAsync(transition), ActivityOptionsCatalog.Jira));
                break;
            case CaseActionKind.AssignJira when _s.Data.Jira is { } jira && action.AssigneeOid is { Length: > 0 } assignee:
                JiraAssignRequest assign = new(tenant, caseId, jira.IssueKey, assignee, action.EventKey);
                await BestEffortAsync("AssignJiraIssue", Workflow.ExecuteActivityAsync((IJiraActivities a) => a.AssignJiraIssueAsync(assign), ActivityOptionsCatalog.Jira));
                break;
            case CaseActionKind.CommentJira when _s.Data.Jira is { } jira:
                JiraCommentRequest comment = new(tenant, caseId, jira.IssueKey, action.JiraComment!.Value, action.EventKey, action.Refs, _s.Data.Pr,
                    _s.Start.RequesterOid);
                await BestEffortAsync("CommentJiraIssue", Workflow.ExecuteActivityAsync((IJiraActivities a) => a.CommentJiraIssueAsync(comment), ActivityOptionsCatalog.Jira));
                break;
            case CaseActionKind.StopPr when _s.Data.Pr is { } pr:
                PrCommentRequest stopped = new(pr, caseId, action.EventKey, PrCommentKind.Stopped, []);
                PrLabelRequest label = new(pr, caseId, [PrLabels.Stopped]);
                await BestEffortAsync("PostPrComment", Workflow.ExecuteActivityAsync((IGitHubActivities a) => a.PostPrCommentAsync(stopped), ActivityOptionsCatalog.GitHub));
                await BestEffortAsync("AddPrLabels", Workflow.ExecuteActivityAsync((IGitHubActivities a) => a.AddPrLabelsAsync(label), ActivityOptionsCatalog.GitHub));
                break;
            case CaseActionKind.RequestCiRerun when _s.Data.Pr is { } pr && action.RunId is { } runId:
                CiRerunRequest rerun = new(pr, caseId, runId, _s.CaseOwnerOid);
                await BestEffortAsync("RequestCiRerun", Workflow.ExecuteActivityAsync((IGitHubActivities a) => a.RequestCiRerunAsync(rerun), ActivityOptionsCatalog.GitHub));
                break;
            case CaseActionKind.PrivateNotice:
                PrivateNoticeRequest notice = new(tenant, caseId, _s.Start.Channel, _s.Start.RequesterOid, action.Notice!.Value, action.EventKey);
                await BestEffortAsync("PostPrivateNotice", Workflow.ExecuteActivityAsync((IChatActivities a) => a.PostPrivateNoticeAsync(notice), ActivityOptionsCatalog.Chat));
                break;
            case CaseActionKind.PrivacyTicket:
                PrivacyTicketRequest ticket = new(tenant, caseId, action.Ticket!.Value, action.EventKey, action.Refs.FirstOrDefault(), _s.Start.Channel);
                await BestEffortAsync("OpenPrivacyTicket", Workflow.ExecuteActivityAsync((IJiraActivities a) => a.OpenPrivacyTicketAsync(ticket), ActivityOptionsCatalog.Jira));
                break;
            case CaseActionKind.Guardrail:
                GuardrailEventRequest guardrail = new(tenant, caseId, action.Guardrail!.Value, action.EventKey, Workflow.UtcNow, _s.RepoId(), _s.Start.Channel.Channel);
                await BestEffortAsync("RecordGuardrailEvent", Workflow.ExecuteActivityAsync((IControlActivities a) => a.RecordGuardrailEventAsync(guardrail), ActivityOptionsCatalog.Integrations));
                break;
            case CaseActionKind.OpsNotice:
                OpsNoticeRequest ops = new(tenant, caseId, action.OpsNotice!.Value, action.EventKey, _s.Name, action.ReasonCode);
                await BestEffortAsync("PostOpsNotice", Workflow.ExecuteActivityAsync((IChatActivities a) => a.PostOpsNoticeAsync(ops), ActivityOptionsCatalog.Chat));
                break;
            case CaseActionKind.AdjustBudget:
                CaseBudgetAdjustment adjustment = new(tenant, caseId, action.NewCapUsd, action.BudgetReason!.Value, action.EventKey, _s.Data.Tier, action.GateId, action.AssigneeOid);
                await BestEffortAsync("AdjustCaseBudget", Workflow.ExecuteActivityAsync((IControlActivities a) => a.AdjustCaseBudgetAsync(adjustment), ActivityOptionsCatalog.Integrations));
                break;
            case CaseActionKind.Supersede:
                SupersedeRequest supersede = new(tenant, caseId, action.ArtifactIds, action.EventKey, action.ReasonCode ?? "rerun");
                LedgerEventInput ledger = new(tenant, caseId, action.EventKey, ActorKind.System, "autodev-orchestrator", "case.rerun", _s.WorkflowId,
                    null, _s.Data.PolicyVersion, null, null, Workflow.UtcNow);
                await BestEffortAsync("MarkSuperseded", Workflow.ExecuteActivityAsync((IArtifactActivities a) => a.MarkSupersededAsync(supersede), ActivityOptionsCatalog.ArtifactIo));
                await BestEffortAsync("AppendLedgerEvent", Workflow.ExecuteActivityAsync((ILedgerActivities a) => a.AppendLedgerEventAsync(ledger), ActivityOptionsCatalog.ArtifactIo));
                break;
            case CaseActionKind.StartLearning:
                await StartLearningAsync();
                break;
            case CaseActionKind.DropSoftClaim when _s.CoordinatorId is { } coordinatorId:
                string caseWorkflowId = _s.WorkflowId;
                try
                {
                    await Workflow.GetExternalWorkflowHandle<RepoCoordinatorWorkflow>(coordinatorId).SignalAsync(wf => wf.DropClaimAsync(caseWorkflowId));
                }
                catch (Exception e) when (e is TemporalException && !TemporalException.IsCanceledException(e))
                {
                    Workflow.Logger.NotificationDebt("DropClaim", e.GetType().Name);
                }
                break;
        }
    }

    /// <summary>Thread posts go to the AppSec channel for security-sensitive cases and to <c>#autodev-shadow</c> for L0.</summary>
    private ChannelRef NoticeChannel() =>
        _s.Data.SecuritySensitive && _s.Data.Routing?.AppSecChannel is { } appSec ? appSec
        : _s.Data.Mode == InvestigationMode.Shadow && _s.Data.Routing?.ShadowChannel is { } shadow ? shadow
        : _s.Start.Channel;

    private async Task CreateJiraAsync()
    {
        // Synthetic probes skip Jira; so do cases without a brief or a Jira project in the service catalog.
        if (_s.Start.Synthetic || _s.Data.Jira is not null || _s.Data.Routing?.JiraProject is not { } project
            || !_s.Data.LatestArtifacts.TryGetValue(Contracts.Artifacts.ArtifactTypes.IntakeCaseBrief, out ArtifactRef? brief))
            return;
        // "On request of" names the requester by OID; the activity renders it through the principal directory (Section 8.6).
        JiraIssueRequest request = new(_s.ScopeFor(PhaseKind.Intake), project, _s.Data.Kind ?? CaseKind.Bug, brief, _s.Data.SecuritySensitive,
            _s.Data.Routing.Component, RequesterOid: _s.Start.RequesterOid);
        JiraLink? link = await BestEffortAsync("CreateOrLinkJiraIssue",
            Workflow.ExecuteActivityAsync((IJiraActivities a) => a.CreateOrLinkJiraIssueAsync(request), ActivityOptionsCatalog.Jira));
        if (link is not null) _s = _s.WithJira(link);
    }

    /// <summary>Edits the case card in place; true when it worked.</summary>
    private async Task<bool> UpdateCardAsync()
    {
        CaseCard card = _s.CaseCard();
        ChatMessageRef? updated = await BestEffortAsync("UpdateCaseCard",
            Workflow.ExecuteActivityAsync((IChatActivities a) => a.UpdateCaseCardAsync(card), ActivityOptionsCatalog.Chat));
        if (updated is not null && card.CardType == CardTypes.Case && card.Channel == _s.Start.Channel) _s = _s.WithCaseCard(updated);
        return updated is not null;
    }

    /// <summary>Starts <c>LearningWorkflow</c> with <c>ParentClosePolicy.Abandon</c>: the case closes without waiting for it.</summary>
    private async Task StartLearningAsync()
    {
        PhaseInput input = _s.PhaseInput(PhaseKind.Learn);
        ChildWorkflowOptions options = new()
        {
            Id = WorkflowIds.Learning(_s.CaseId),
            TaskQueue = TaskQueues.Phases,
            ParentClosePolicy = ParentClosePolicy.Abandon,
            ExecutionTimeout = input.Budget.SoftDeadline + TimeSpan.FromMinutes(15),
        };
        try
        {
            await Workflow.StartChildWorkflowAsync((LearningWorkflow wf) => wf.RunAsync(input), options);
        }
        catch (Exception e) when (e is TemporalException && !TemporalException.IsCanceledException(e))
        {
            Workflow.Logger.NotificationDebt("LearningWorkflow", e.GetType().Name);   // learning is best-effort
        }
    }

    /// <summary>Renewal runs beside the awaited child, so a long phase cannot outlive its 6 h lease (Section 10.2).</summary>
    private void StartLeaseRenewal()
    {
        if (_leaseRenewal is not null || _s.Lease is not { } lease) return;
        var stop = CancellationTokenSource.CreateLinkedTokenSource(Workflow.CancellationToken);
        _leaseRenewal = stop;
        ExternalWorkflowHandle<RepoCoordinatorWorkflow> coordinator = Workflow.GetExternalWorkflowHandle<RepoCoordinatorWorkflow>(lease.CoordinatorId);
        string leaseId = lease.LeaseId;
        _ = Workflow.RunTaskAsync(async () =>
        {
            try
            {
                while (true)
                {
                    await Workflow.DelayAsync(CaseLimits.LeaseRenewEvery, stop.Token);
                    try
                    {
                        await coordinator.SignalAsync(wf => wf.RenewAsync(leaseId));
                    }
                    catch (Exception e) when (e is TemporalException && !TemporalException.IsCanceledException(e))
                    {
                        Workflow.Logger.NotificationDebt("Renew", e.GetType().Name);   // the coordinator's LeaseLost decides
                    }
                }
            }
            catch (Exception e) when (TemporalException.IsCanceledException(e))
            {
                // Stopped: the lease was released or lost, or the case is closing.
            }
        });
    }

    private void StopLeaseRenewal()
    {
        _leaseRenewal?.Cancel();
        _leaseRenewal = null;
    }

    /// <summary>
    /// Releases the lease (keeping a soft claim while a PR is open), any lease request no longer waited for, and every
    /// sandbox of the case. A failed release is logged and forgotten: the coordinator TTL and the sandbox expiry are the backstop.
    /// </summary>
    private async Task ReleaseLeaseAndSandboxAsync()
    {
        StopLeaseRenewal();
        string? coordinatorId = _s.CoordinatorId;
        LeaseRelease? release = _s.Lease is { } lease ? new LeaseRelease(lease.CoordinatorId, lease.LeaseId, KeepSoftClaim: _s.HasOpenPr)
            : _s.Data.LeaseRequestedId is { } pending && _s.Name != CaseStateName.AwaitingRepoLease && coordinatorId is not null
                ? new LeaseRelease(coordinatorId, pending, KeepSoftClaim: false)
                : null;
        if (release is not null)
        {
            try
            {
                await Workflow.ExecuteActivityAsync((IRepoActivities a) => a.ReleaseRepoLeaseAsync(release), ActivityOptionsCatalog.Integrations);
            }
            catch (ActivityFailureException e) when (!TemporalException.IsCanceledException(e))
            {
                Workflow.Logger.ReleaseFailed("lease", FailureClassifierType(e));
            }
            _s = _s.WithoutLease();
            if (_s.Name != CaseStateName.AwaitingRepoLease) _s = _s.WithoutLeaseRequest();
        }
        if (_s.HasSandbox)
        {
            SandboxReleaseRequest sandbox = new(_s.Tenant, _s.CaseId);
            try
            {
                await Workflow.ExecuteActivityAsync((ISandboxActivities a) => a.ReleaseSandboxAsync(sandbox), ActivityOptionsCatalog.Sandbox);
            }
            catch (ActivityFailureException e) when (!TemporalException.IsCanceledException(e))
            {
                Workflow.Logger.ReleaseFailed("sandbox", FailureClassifierType(e));
            }
            _s = _s.WithoutSandbox();
        }
    }

    /// <summary>Best-effort write (Section 10.5): exhaustion records notification debt instead of failing or parking the case.</summary>
    private async Task<T?> BestEffortAsync<T>(string action, Task<T> write) where T : class
    {
        try
        {
            return await write;
        }
        catch (ActivityFailureException e) when (!TemporalException.IsCanceledException(e))
        {
            RecordDebt(action, e);
            return null;
        }
    }

    private async Task BestEffortAsync(string action, Task write)
    {
        try
        {
            await write;
        }
        catch (ActivityFailureException e) when (!TemporalException.IsCanceledException(e))
        {
            RecordDebt(action, e);
        }
    }

    private void RecordDebt(string action, Exception e)
    {
        _s = _s.WithNotificationDebt(true);
        Workflow.UpsertTypedSearchAttributes(AutoDevSearchAttributes.NotificationDebt.ValueSet(true));
        Workflow.Logger.NotificationDebt(action, FailureClassifierType(e));
    }
}
