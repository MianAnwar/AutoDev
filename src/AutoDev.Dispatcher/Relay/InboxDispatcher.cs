using System.Diagnostics.CodeAnalysis;
using AutoDev.Contracts;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using AutoDev.Data.Cases;
using AutoDev.Data.Inbox;
using AutoDev.Edge.Security.Identity;
using AutoDev.Edge.Security.Inbox;
using AutoDev.Edge.Security.Temporal;
using Microsoft.Extensions.DependencyInjection;
using Temporalio.Exceptions;

namespace AutoDev.Dispatcher.Relay;

/// <summary>
/// Turns one inbox row into its Temporal call (spec Sections 3.1, 3.3, 4.2, 4.6 and 10.4), with inbox refs only:
/// <list type="bullet">
/// <item>chat mention: resolve the sender, map the thread to its case (one case per thread; <c>reopen</c> allocates a new case
/// with <c>reopenOf</c>), sign the <c>RegisterMessage</c> envelope and send it as update-with-start;</item>
/// <item>gate click: send <c>SubmitDecision</c> with the signer-minted token from the row's <c>actor_token</c> column, update ID
/// <c>{gateId}:{actorOid}:{nonce}</c>;</item>
/// <item>GitHub webhook: sign a <c>PrEvent</c> or <c>CiEvent</c> hint and signal the case, found from the <c>autodev/</c> head
/// branch or else the read model's PR-to-case index.</item>
/// </list>
/// Business refusals (closed case, rejected Update) are <see cref="DispatchStatus.Dropped"/>; infrastructure faults throw.
/// </summary>
public sealed class InboxDispatcher(
    IEdgeWorkflowClient temporal,
    ICaseThreadStore threads,
    ICaseReadModel cases,
    IntakeGate intake,
    IActorDirectory directory,
    [FromKeyedServices(KeyPurpose.SignalEnvelope)] ITokenSigner envelopes,
    DispatcherOptions options,
    TimeProvider time)
{
    /// <summary>The case ID recorded on rows that reached no case.</summary>
    public const string NoCase = "-";

    /// <summary>Dispatches <paramref name="entry"/>.</summary>
    public Task<DispatchOutcome> DispatchAsync(InboxEntry entry, CancellationToken cancellationToken = default)
    {
        InboxRouting routing = InboxRouting.FromJson(entry.Row.RoutingJson);
        return routing.Kind switch
        {
            InboxRoutingKinds.ChatMessage => ChatMessageAsync(entry.Row, routing, cancellationToken),
            InboxRoutingKinds.GateDecision => GateDecisionAsync(entry.Row, routing, cancellationToken),
            InboxRoutingKinds.GitHubPr or InboxRoutingKinds.GitHubCi => GitHubHintAsync(entry.Row, routing, cancellationToken),
            InboxRoutingKinds.PortalText => Task.FromResult(DispatchOutcome.Dropped("referenced_by_decision")),
            _ => Task.FromResult(DispatchOutcome.Dropped("unknown_kind")),
        };
    }

    private async Task<DispatchOutcome> ChatMessageAsync(InboxRow row, InboxRouting routing, CancellationToken cancellationToken)
    {
        if (routing.Platform is not { } platform || routing.Workspace is null || routing.Channel is null || routing.Thread is null || routing.SenderId is null)
            return DispatchOutcome.Dropped("malformed_routing");
        var channel = new ChannelRef(platform, routing.Workspace, routing.Channel, routing.Thread);
        string threadKey = channel.ThreadKey();

        DirectoryResult sender = platform == ChatPlatform.Slack
            ? await directory.ResolveSlackUserAsync(routing.Workspace, routing.SenderId, cancellationToken).ConfigureAwait(false)
            : await directory.ResolveEntraUserAsync(routing.SenderId, cancellationToken).ConfigureAwait(false);
        // TODO(spec §8.5): tell an ineligible sender privately why AutoDev did not act (G2 PostPrivateNotice).
        if (!sender.IsResolved) return DispatchOutcome.Dropped("sender_" + sender.RejectReason);

        DateTimeOffset now = time.GetUtcNow();
        CaseThread? current = await threads.FindByThreadAsync(threadKey, cancellationToken).ConfigureAwait(false);
        bool opensCase = current is null || routing.Command == ChatCommands.Reopen;
        // TODO(spec §8.7): post the "queued while intake is paused" notice once per thread.
        if (opensCase && await intake.IsPausedAsync(options.Tenant, channel, cancellationToken).ConfigureAwait(false))
            return DispatchOutcome.Deferred("k1_intake_paused");

        (CaseThread thread, bool created) = await MapThreadAsync(row, routing, threadKey, current, now, cancellationToken).ConfigureAwait(false);
        var start = new CaseStart(options.Tenant, thread.CaseId, channel, row.ToRef(), sender.EntraOid!, row.ReceivedAt, thread.ReopenOf, row.Synthetic);
        var message = new InboundMessage(thread.CaseId, threadKey, row.ToRef(), created ? InboundMessageKind.FirstMessage : InboundMessageKind.ThreadReply,
            row.ReceivedAt, sender.EntraOid);
        message = message with { Envelope = await SignAsync(message, row.Key, now, cancellationToken).ConfigureAwait(false) };

        try
        {
            await temporal.RegisterMessageAsync(CaseUpdateWithStart.RegisterMessage(start, message), cancellationToken).ConfigureAwait(false);
        }
        catch (WorkflowAlreadyStartedException)
        {
            // RejectDuplicate: the case is closed and never restarts; only "@AutoDev reopen" opens a new case.
            return DispatchOutcome.Dropped("case_closed", thread.CaseId);
        }
        catch (WorkflowUpdateFailedException)
        {
            return DispatchOutcome.Dropped("message_rejected", thread.CaseId);
        }
        return DispatchOutcome.Dispatched(thread.CaseId);
    }

    /// <summary>
    /// One case per thread. A reopen allocates a new case with <c>reopenOf</c>, keyed by this inbox row: a relay retry or a
    /// redelivery of the same row gets the case its first delivery allocated (spec Section 10.4).
    /// TODO(spec §8.5): only the requester or case owner may reopen; the dispatcher has no requester index to check it against.
    /// </summary>
    private async Task<(CaseThread Thread, bool Created)> MapThreadAsync(InboxRow row, InboxRouting routing, string threadKey, CaseThread? current,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (current is not null && routing.Command == ChatCommands.Reopen)
            return (await threads.ReopenAsync(threadKey, row.Key, now, cancellationToken).ConfigureAwait(false), true);
        CaseThreadResult result = await threads.GetOrCreateAsync(threadKey, options.Tenant, now, cancellationToken).ConfigureAwait(false);
        return (result.Thread, result.Created);
    }

    private async Task<DispatchOutcome> GateDecisionAsync(InboxRow row, InboxRouting routing, CancellationToken cancellationToken)
    {
        GateCardAction? card = routing.Card;
        string? caseId = card?.CaseId;
        // No token: the signer refused or timed out, or the 5-minute token expired and was purged before this relay.
        // TODO(spec §8.5): a missing token (signer rejection or timeout) should reach the clicker as a private notice.
        if (row.ActorToken?.Token is not { } token) return DispatchOutcome.Dropped("signer_" + (routing.SignerRejection ?? "missing"), caseId);
        if (card is null || !card.IsWellFormed() || routing.Platform is not { } platform || routing.Channel is null || routing.MessageId is null)
            return DispatchOutcome.Dropped("malformed_card", caseId);

        string actorOid;
        try
        {
            actorOid = VerifiedActorToken.Read(token).EntraOid; // the gate validator verifies; this only builds the update ID
        }
        catch (FormatException)
        {
            return DispatchOutcome.Dropped("malformed_token", caseId);
        }
        // The option is the clicked card's, which the signer also minted as the token's opt claim. A chat card carries no
        // overlap or quarantine acknowledgement and no new cap (gates that need them are decided in the portal), so none is
        // claimed here: the gate refuses an Approve that needs one.
        var request = new GateDecisionRequest(card.GateId, card.PlanVersion, card.PlanSha256, card.Nonce, token, card.Decision, card.Option,
            routing.HasComment ? row.ToRef() : null, new CardCopy(platform, routing.Channel, routing.MessageId),
            OverlapAcknowledged: false, QuarantineAcknowledged: false, NewCapUsd: null);
        try
        {
            await temporal.SubmitDecisionAsync(card.GateId, request, IdempotencyKeys.GateDecisionUpdateId(card.GateId, actorOid, card.Nonce), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (WorkflowUpdateFailedException)
        {
            return DispatchOutcome.Dropped("decision_rejected", card.CaseId);
        }
        catch (RpcException e) when (e.Code == RpcException.StatusCode.NotFound)
        {
            return DispatchOutcome.Dropped("gate_closed", card.CaseId);
        }
        return DispatchOutcome.Dispatched(card.CaseId);
    }

    private async Task<DispatchOutcome> GitHubHintAsync(InboxRow row, InboxRouting routing, CancellationToken cancellationToken)
    {
        if (!TryParseRepo(routing.Repo, out RepoId? repo)) return DispatchOutcome.Dropped("malformed_routing");
        string? caseId = AutoDevBranch.TryParseCaseId(routing.HeadRef, out string? fromBranch)
            ? fromBranch
            : await FindCaseByPrAsync(repo, routing.PrNumber, cancellationToken).ConfigureAwait(false);
        if (caseId is null) return DispatchOutcome.Dropped("no_case");

        string deliveryId = row.Key.StartsWith("gh:", StringComparison.Ordinal) ? row.Key[3..] : row.Key;
        DateTimeOffset now = time.GetUtcNow();
        ISignedMessage hint;
        string signal;
        if (routing.Kind == InboxRoutingKinds.GitHubCi)
        {
            if (routing.RunId is not { } runId || routing.HeadSha is null) return DispatchOutcome.Dropped("malformed_routing", caseId);
            // Runs of fork PRs carry no PR number; 0 is a hint value, and the case reads the PR with FetchPrState.
            var ci = new CiEvent(caseId, deliveryId, repo, routing.PrNumber ?? 0, routing.HeadSha, runId,
                routing.WorkflowName ?? "", MapConclusion(routing.Conclusion), row.ReceivedAt);
            hint = ci with { Envelope = await SignAsync(ci, row.Key, now, cancellationToken).ConfigureAwait(false) };
            signal = WorkflowMessages.Case.CiEvent;
        }
        else
        {
            if (MapPrEvent(routing) is not { } kind || routing.PrNumber is not { } number) return DispatchOutcome.Dropped("ignored_action", caseId);
            var pr = new PrEvent(caseId, deliveryId, kind, repo, number, routing.HeadSha ?? "", row.ReceivedAt, routing.CommentId,
                routing.SenderLogin);
            hint = pr with { Envelope = await SignAsync(pr, row.Key, now, cancellationToken).ConfigureAwait(false) };
            signal = WorkflowMessages.Case.PrEvent;
        }

        try
        {
            await temporal.SignalCaseAsync(caseId, signal, hint, cancellationToken).ConfigureAwait(false);
        }
        catch (RpcException e) when (e.Code == RpcException.StatusCode.NotFound)
        {
            return DispatchOutcome.Dropped("case_closed", caseId);
        }
        return DispatchOutcome.Dispatched(caseId);
    }

    /// <summary>The case of a PR whose payload has no head branch (issue comments), from the read model's PR-to-case index.</summary>
    private async Task<string?> FindCaseByPrAsync(RepoId repo, int? number, CancellationToken cancellationToken) =>
        number is { } pr ? (await cases.FindByPrAsync(options.Tenant, repo, pr, cancellationToken).ConfigureAwait(false))?.CaseId : null;

    private static bool TryParseRepo(string? fullName, [NotNullWhen(true)] out RepoId? repo)
    {
        repo = null;
        if (fullName is null) return false;
        try
        {
            repo = RepoId.Parse(fullName);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private Task<SignedEnvelope> SignAsync(ISignedMessage message, string nonce, DateTimeOffset now, CancellationToken cancellationToken) =>
        SignalEnvelopes.SignAsync(message, envelopes, now, options.EnvelopeLifetime, nonce, cancellationToken);

    /// <summary>The <see cref="PrEventKind"/> of a PR, review or comment webhook; null for actions that are not hints.</summary>
    public static PrEventKind? MapPrEvent(InboxRouting routing) => (routing.GitHubEvent, routing.GitHubAction) switch
    {
        ("pull_request", "opened") => PrEventKind.Opened,
        ("pull_request", "synchronize") => PrEventKind.Synchronized,
        ("pull_request", "reopened") => PrEventKind.Reopened,
        ("pull_request", "closed") => routing.Merged ? PrEventKind.Merged : PrEventKind.Closed,
        ("pull_request_review", "submitted") => PrEventKind.ReviewSubmitted,
        ("pull_request_review_comment", "created") => PrEventKind.ReviewComment,
        ("issue_comment", "created") => PrEventKind.ReviseCommand,
        _ => null,
    };

    /// <summary>Maps a GitHub conclusion; an absent conclusion is a run in progress.</summary>
    public static CiConclusion MapConclusion(string? conclusion) => conclusion switch
    {
        null => CiConclusion.Pending,
        "success" => CiConclusion.Success,
        "failure" => CiConclusion.Failure,
        "cancelled" => CiConclusion.Cancelled,
        "timed_out" => CiConclusion.TimedOut,
        "action_required" => CiConclusion.ActionRequired,
        "neutral" => CiConclusion.Neutral,
        "skipped" => CiConclusion.Skipped,
        "stale" => CiConclusion.Stale,
        _ => CiConclusion.Pending,
    };
}
