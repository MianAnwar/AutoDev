using System.Diagnostics;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Audit;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using AutoDev.Data.Cases;
using AutoDev.Data.Inbox;
using AutoDev.Data.KillSwitches;
using AutoDev.Data.Ledger;
using AutoDev.Edge.Security;
using AutoDev.Edge.Security.Inbox;
using AutoDev.Edge.Security.Signer;
using AutoDev.Edge.Security.Temporal;
using AutoDev.Edge.Security.Verification;
using AutoDev.Portal.Security;
using Microsoft.Extensions.Options;
using Temporalio.Exceptions;

namespace AutoDev.Portal.Actions;

/// <summary>
/// The portal's state-changing actions (spec Sections 4.6, 4.7, 8.4, 8.5 and 8.7). Each one gets a <c>VerifiedActor</c> token
/// from the approval signer for the signed-in user's ID token, then sends the Update; validators in the workflows make the
/// final decision. Results are stable codes shown on the page; nothing here trusts the browser beyond the form values.
/// </summary>
public sealed class PortalCommands(
    IEdgeWorkflowClient temporal,
    IApprovalSignerClient signer,
    InboxWriter inbox,
    ICaseReadModel cases,
    IKillSwitchStore switches,
    ILedgerStore ledger,
    IResumeAssertionStore assertions,
    ITrustedKeySource trustedKeys,
    [FromKeyedServices(KeyPurpose.KillSwitch)] ITokenSigner killSwitchSigner,
    IOptions<PortalOptions> options,
    PortalIdentityOptions oidc,
    IConfiguration config,
    TimeProvider time)
{
    /// <summary>The code that asks the endpoint to send the user through step-up sign-in.</summary>
    public const string StepUpRequired = "step_up_required";

    private readonly bool _production = EdgeMode.IsProduction(config);
    private readonly byte[] _hashKey = options.Value.ActorHashKey is { } key ? Convert.FromBase64String(key) : RandomNumberGenerator.GetBytes(32);

    /// <summary>
    /// Submits a gate decision. What the decision needs comes from the gate itself (<see cref="GateView"/>):
    /// <list type="bullet">
    /// <item>step-up and a written reason when it requires step-up (review finding SEC-7), with the case tier High as a floor
    /// so a view without the flag still fails closed; the signer must see the gate's authentication context in <c>acrs</c>;</item>
    /// <item>a plan option for an Approve on a PlanApproval gate, minted into the token as <c>opt</c> (SEC-2);</item>
    /// <item>the overlap and quarantine acknowledgements it asks for, and a new cap above the current one for an Approve on a
    /// BudgetExtension gate (FUNC-1). A BudgetExtension gate whose view has no budget cannot be approved here.</item>
    /// </list>
    /// </summary>
    public async Task<DecisionOutcome> DecideAsync(HttpContext http, DecisionForm form, CancellationToken cancellationToken)
    {
        if (!Identifiers.IsCaseId(form.CaseId) || form.GateNumber < 1) return new("malformed");
        string gateId = WorkflowIds.Gate(form.CaseId, form.GateNumber);
        GateView gate;
        CaseStatus status;
        try
        {
            gate = await temporal.GetGateAsync(gateId, cancellationToken);
            status = await temporal.GetStatusAsync(form.CaseId, cancellationToken);
        }
        catch (RpcException e) when (e.Code == RpcException.StatusCode.NotFound)
        {
            return new("stale");
        }
        if (gate.Status != GateStatus.Open || gate.Nonce != form.Nonce || gate.PlanVersion != form.PlanVersion || gate.PlanSha256 != form.PlanSha256)
            return new("stale");

        string? stepUpContext = StepUpContext(gate, status);
        if (stepUpContext is not null)
        {
            if (string.IsNullOrWhiteSpace(stepUpContext)) return new("bad_auth_context");
            if (!HasStepUp(http.User, stepUpContext)) return new(StepUpRequired, stepUpContext);
            if (string.IsNullOrWhiteSpace(form.Reason)) return new("reason_required");
        }

        string? option = string.IsNullOrWhiteSpace(form.Option) ? null : form.Option.Trim();
        bool optionRequired = VerifiedActorToken.RequiresOption(gate.Kind, form.Decision);
        if (optionRequired && option is null) return new("option_required");
        if (option is not null && (!optionRequired || !PlanOptions.All.Contains(option, StringComparer.Ordinal))) return new("malformed");

        bool approve = form.Decision == DecisionKind.Approve;
        if (approve && gate.OverlapAcknowledgementRequired && !form.OverlapAcknowledged) return new("overlap_not_acknowledged");
        if (approve && gate.QuarantineAcknowledgementRequired && !form.QuarantineAcknowledged) return new("quarantine_not_acknowledged");
        decimal? newCap = null;
        if (approve && gate.Kind == GateKind.BudgetExtension)
        {
            if (gate.Budget is not { } budget) return new("budget_unavailable");
            if (form.NewCapUsd is not { } cap || cap <= budget.CurrentCapUsd) return new("bad_cap");
            newCap = cap;
        }

        InboxRef? reason = string.IsNullOrWhiteSpace(form.Reason) ? null : await WriteTextAsync(form.Reason, cancellationToken);
        MintResponse mint = await MintAsync(http, ActorActions.GateDecide, gateId, form.Nonce, stepUpContext is not null, cancellationToken, form.Decision,
            option, stepUpContext);
        if (mint.Rejection == MintRejections.StepUpRequired && stepUpContext is not null) return new(StepUpRequired, stepUpContext);
        if (mint.Token is null) return new("signer_" + mint.Rejection);
        string oid = VerifiedActorToken.Read(mint.Token).EntraOid;
        // Card is null: a portal decision has no chat card copy (the validator accepts src=Portal without one). The
        // acknowledgements are exactly what the approver ticked; nothing is assumed for them.
        var request = new GateDecisionRequest(gateId, form.PlanVersion, form.PlanSha256, form.Nonce, mint.Token, form.Decision, option, reason,
            Card: null, OverlapAcknowledged: form.OverlapAcknowledged, QuarantineAcknowledged: form.QuarantineAcknowledged, NewCapUsd: newCap);
        try
        {
            await temporal.SubmitDecisionAsync(gateId, request, IdempotencyKeys.GateDecisionUpdateId(gateId, oid, form.Nonce), cancellationToken);
        }
        catch (WorkflowUpdateFailedException)
        {
            return new("rejected");
        }
        return new("submitted");
    }

    /// <summary>
    /// The authentication context a decision on <paramref name="gate"/> must step up to, or null when it needs no step-up. The
    /// gate's <see cref="GateView.RequiresStepUp"/> decides; a High case tier also requires it (fail closed while a gate view
    /// does not carry the flag). The context is the gate's <see cref="GateView.RequiredAuthContext"/>, else the configured one.
    /// </summary>
    public string? StepUpContext(GateView gate, CaseStatus status) =>
        gate.RequiresStepUp || status.Tier == RiskTier.High ? gate.RequiredAuthContext ?? oidc.StepUpAuthContext : null;

    /// <summary>Re-runs a parked case's phase in Retry mode (operator role; the validator checks it again).</summary>
    public async Task<string> RerunAsync(HttpContext http, RerunForm form, CancellationToken cancellationToken)
    {
        if (!Identifiers.IsCaseId(form.CaseId) || form.FromAttempt < 1 || !ReasonCodes.Rerun.Contains(form.ReasonCode)) return "malformed";
        if (!PortalClaims.HasRole(http.User, ActorRole.PlatformOnCall)) return "forbidden";
        MintResponse mint = await MintAsync(http, ActorActions.CaseRerun, WorkflowIds.Case(form.CaseId), null, false, cancellationToken);
        if (mint.Token is null) return "signer_" + mint.Rejection;
        // TODO(spec §4.7): Override (new config or guidance) and Rebase (new pin) modes need artifact pickers; only Retry is offered.
        var request = new RerunPhaseRequest(mint.Token, form.Phase, form.FromAttempt, RerunMode.Retry, form.ReasonCode);
        try
        {
            await temporal.RerunPhaseAsync(form.CaseId, request, $"rerun:{VerifiedActorToken.Read(mint.Token).TokenId}", cancellationToken);
        }
        catch (WorkflowUpdateFailedException)
        {
            return "rejected";
        }
        return "submitted";
    }

    /// <summary>
    /// Engages a kill switch: records it, ledgers it, and for K2 and K3 sends the signed batch <c>Pause</c>. Who may engage:
    /// K1 OPS; K2 OPS or SEC; K3 SEC (spec Section 8.7).
    /// </summary>
    public async Task<string> EngageAsync(HttpContext http, EngageForm form, CancellationToken cancellationToken)
    {
        if (!ReasonCodes.IsCode(form.ReasonCode) || form.Level is PauseLevel.Operator or PauseLevel.K4) return "malformed";
        if ((form.ScopeKind == KillSwitchScopeKind.Global) != string.IsNullOrWhiteSpace(form.ScopeValue)) return "malformed";
        if (PortalClaims.Oid(http.User) is not { } oid || !MayEngage(http.User, form.Level)) return "forbidden";

        DateTimeOffset now = time.GetUtcNow();
        var scope = new KillSwitchScope(form.ScopeKind, form.ScopeKind == KillSwitchScopeKind.Global ? null : form.ScopeValue!.Trim());
        string commandId = "pause_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12));
        KillSwitchState state = await switches.EngageAsync(new KillSwitchEngagement(form.Level, scope, form.ReasonCode, now, commandId, IdHash(oid)),
            cancellationToken);
        await ledger.AppendAsync(Event($"killswitch:{state.Id}:engaged", oid, "killswitch.engaged", scope.Key(), now), cancellationToken);

        if (form.Level >= PauseLevel.K2)
        {
            var command = new PauseCommand(state.CommandId ?? commandId, form.Level, scope, form.ReasonCode, now);
            command = command with
            {
                Envelope = await SignalEnvelopes.SignAsync(command, killSwitchSigner, now, SignalEnvelopes.MaxLifetime, command.CommandId, cancellationToken),
            };
            // Non-tenant scopes have no search attribute: the batch reaches every running case of the tenant, and each
            // CaseWorkflow applies the command only when the scope covers it.
            await temporal.PauseBatchAsync(command, RunningCasesQuery(), cancellationToken);
        }
        // TODO(spec §8.7): set the App Configuration flag every gateway reads (FeatureManagement writer not pinned); K3 also
        // batch-cancels agent activities and makes the LLM gateway deny.
        return "engaged";
    }

    /// <summary>
    /// Records one step-up <c>case.resume</c> assertion in the store shared by every portal replica; when
    /// <see cref="ResumeRules"/> are satisfied (K2 and above: distinct APO and SEC), sends <c>Resume</c> to the paused cases,
    /// releases the switch and clears the assertions.
    /// </summary>
    public async Task<string> ResumeAsync(HttpContext http, ResumeForm form, CancellationToken cancellationToken)
    {
        IReadOnlyList<KillSwitchState> active = await switches.GetActiveAsync(cancellationToken);
        if (active.FirstOrDefault(s => s.Id == form.SwitchId) is not { } engaged) return "not_found";
        if (PortalClaims.Oid(http.User) is not { } oid) return "forbidden";
        if (!HasStepUp(http.User)) return StepUpRequired;

        string commandId = engaged.CommandId ?? engaged.Id;
        MintResponse mint = await MintAsync(http, ActorActions.CaseResume, commandId, null, true, cancellationToken);
        if (mint.Token is null) return "signer_" + mint.Rejection;

        DateTimeOffset now = time.GetUtcNow();
        VerifiedActor minted = VerifiedActorToken.Read(mint.Token);
        IReadOnlyList<ResumeAssertion> live = await assertions.AddAsync(new ResumeAssertion(commandId, minted.EntraOid, mint.Token, minted.ExpiresAt, now),
            now, cancellationToken);
        var request = new ResumeRequest(live.Select(a => a.Token).ToList(), commandId);
        ResumeDecision decision = ResumeRules.Evaluate(request, engaged.Level, commandId, await trustedKeys.GetActorKeysAsync(cancellationToken), now);
        if (!decision.Satisfied) return "assertion_recorded";

        if (engaged.Level != PauseLevel.K1)
        {
            foreach (CaseStatus paused in await cases.ListAsync(options.Value.Tenant, nameof(CaseStateName.Paused), 1000, cancellationToken))
            {
                try
                {
                    await temporal.ResumeAsync(paused.CaseId, request, $"resume:{commandId}:{paused.CaseId}", cancellationToken);
                }
                catch (Exception e) when (e is WorkflowUpdateFailedException or RpcException { Code: RpcException.StatusCode.NotFound })
                {
                    // Paused by another command, or already closed: its validator refused this resume.
                }
            }
        }
        await switches.ReleaseAsync(engaged.Id, now, IdHash(oid), cancellationToken);
        await ledger.AppendAsync(Event($"killswitch:{engaged.Id}:released", oid, "killswitch.released", engaged.Scope.Key(), now), cancellationToken);
        await assertions.ClearAsync(commandId, cancellationToken);
        return "resumed";
    }

    /// <summary>True when <paramref name="user"/> may engage <paramref name="level"/> (spec Section 8.7 "Who").</summary>
    public static bool MayEngage(ClaimsPrincipal user, PauseLevel level) => level switch
    {
        PauseLevel.K1 => PortalClaims.HasRole(user, ActorRole.PlatformOnCall),
        PauseLevel.K2 => PortalClaims.HasRole(user, ActorRole.PlatformOnCall) || PortalClaims.HasRole(user, ActorRole.SecurityChampion),
        PauseLevel.K3 => PortalClaims.HasRole(user, ActorRole.SecurityChampion),
        _ => false,
    };

    private bool HasStepUp(ClaimsPrincipal user) => HasStepUp(user, oidc.StepUpAuthContext);

    private bool HasStepUp(ClaimsPrincipal user, string authContext) =>
        PortalClaims.Identity(user) is { } identity && identity.HasStepUp(authContext, oidc.StepUpMaxAge, time.GetUtcNow());

    private async Task<MintResponse> MintAsync(HttpContext http, string action, string subject, string? nonce, bool stepUp, CancellationToken cancellationToken,
        DecisionKind? decision = null, string? option = null, string? authContext = null)
    {
        string? idToken = await PortalClaims.IdTokenAsync(http, oidc, _production, time);
        if (idToken is null) return MintResponse.Rejected("no_id_token");
        try
        {
            return await signer.MintForPortalAsync(new PortalMintRequest(idToken, action, subject, nonce, stepUp, decision, option, authContext),
                cancellationToken);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return MintResponse.Rejected(MintRejections.SignerUnavailable);
        }
    }

    private async Task<InboxRef> WriteTextAsync(string text, CancellationToken cancellationToken)
    {
        string key = "portal:" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        InboxWrite write = await inbox.WriteAsync(new InboxSubmission(options.Value.Tenant, key, "portal", Encoding.UTF8.GetBytes(text),
            "text/plain; charset=utf-8", new InboxRouting { Kind = InboxRoutingKinds.PortalText }), cancellationToken);
        return write.Ref ?? throw new InvalidOperationException("A fresh portal text key already existed");
    }

    private string RunningCasesQuery() =>
        $"WorkflowType = '{WorkflowTypes.Case}' AND ExecutionStatus = 'Running' AND Tenant = '{options.Value.Tenant.Replace("'", "", StringComparison.Ordinal)}'";

    private LedgerEventInput Event(string eventKey, string oid, string action, string objectRef, DateTimeOffset at) =>
        new(options.Value.Tenant, null, eventKey, ActorKind.Human, oid, action, objectRef, null, null, null, Activity.Current?.TraceId.ToHexString(), at,
            LedgerEventClass.System);

    private string IdHash(string oid) => Identifiers.ActorIdHash(_hashKey, oid);
}

/// <summary>The result of <see cref="PortalCommands.DecideAsync"/>: a stable code shown on the page.</summary>
/// <param name="StepUpAuthContext">With <see cref="PortalCommands.StepUpRequired"/>: the authentication context the step-up
/// sign-in must satisfy.</param>
public sealed record DecisionOutcome(string Code, string? StepUpAuthContext = null);
