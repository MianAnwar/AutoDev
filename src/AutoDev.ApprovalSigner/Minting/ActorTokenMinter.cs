using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using AutoDev.Edge.Security.Signer;
using AutoDev.Edge.Security.Identity;
using AutoDev.Edge.Security.Verification;
using AutoDev.Contracts;
using AutoDev.Contracts.Audit;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using AutoDev.Data.Ledger;
using AutoDev.Observability;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AutoDev.ApprovalSigner.Minting;

/// <summary>
/// The only place that mints <c>VerifiedActor</c> tokens (spec Sections 3.1, 4.6 and 8.5). It verifies the raw signed chat
/// request or the portal ID token itself, resolves the clicker to an Entra object ID, reads live group roles, and mints a
/// 5-minute ES256 token bound to the action, subject and nonce that embeds the request hash. A <c>gate.decide</c> token also
/// carries the decision (<c>dec</c>) and the plan option (<c>opt</c>, review finding SEC-2): the clicked card's for chat, the
/// submitted form's for the portal, so it can never be replayed as another decision or counted for another option. A portal
/// step-up must satisfy the gate's required authentication context (review finding SEC-7). Every mint and every rejection is
/// ledgered (action <c>actor_token.minted</c> or <c>actor_token.rejected.{reason}</c>).
/// </summary>
public sealed class ActorTokenMinter(
    [FromKeyedServices(KeyPurpose.ActorToken)] ITokenSigner signer,
    ChatClickVerifier chat,
    PortalTokenValidator portal,
    IActorDirectory directory,
    ILedgerStore ledger,
    RejectionTracker rejections,
    SignerOptions options,
    PortalIdentityOptions portalOptions,
    TimeProvider time,
    ILogger<ActorTokenMinter> logger)
{
    private readonly byte[] _hashKey = string.IsNullOrEmpty(options.ActorHashKey) ? RandomNumberGenerator.GetBytes(32) : Convert.FromBase64String(options.ActorHashKey);

    /// <summary>Verifies a forwarded Slack or Teams click and mints a <c>gate.decide</c> token.</summary>
    public async Task<MintResponse> MintForChatAsync(ChatMintRequest request, CancellationToken cancellationToken = default)
    {
        byte[] raw;
        try
        {
            raw = Convert.FromBase64String(request.RawBodyBase64);
        }
        catch (FormatException)
        {
            return await RejectAsync(request.Source, MintRejections.MalformedRequest, null, null, Sha256Hex([]), cancellationToken).ConfigureAwait(false);
        }
        string requestHash = Sha256Hex(raw);
        ClickVerification verification = request.Source switch
        {
            IdentitySource.Slack => chat.VerifySlack(raw, request.Headers),
            IdentitySource.Teams => await chat.VerifyTeamsAsync(raw, request.Headers, cancellationToken).ConfigureAwait(false),
            _ => ClickVerification.Rejected(MintRejections.MalformedRequest),
        };
        if (verification.Click is not { } click)
            return await RejectAsync(request.Source, verification.Rejection!, null, verification.Card?.GateId, requestHash, cancellationToken).ConfigureAwait(false);
        if (click.Card.Option is { } cardOption && !GateOptions.IsWellFormed(cardOption))
            return await RejectAsync(click.Source, MintRejections.BadOption, null, click.Card.GateId, requestHash, cancellationToken).ConfigureAwait(false);

        DirectoryResult who = click.Source == IdentitySource.Slack
            ? await directory.ResolveSlackUserAsync(click.TeamId!, click.UserId, cancellationToken).ConfigureAwait(false)
            : await directory.ResolveEntraUserAsync(click.UserId, cancellationToken).ConfigureAwait(false);
        if (!who.IsResolved)
            return await RejectAsync(click.Source, MintRejections.IdentityRejected, null, click.Card.GateId, requestHash, cancellationToken).ConfigureAwait(false);

        IReadOnlyList<ActorRole> roles = await directory.GetRolesAsync(who.EntraOid!, cancellationToken).ConfigureAwait(false);
        DateTimeOffset now = time.GetUtcNow();
        var actor = new VerifiedActor(who.EntraOid!, roles, ActorActions.GateDecide, click.Card.GateId, click.Card.Nonce, requestHash, click.Source,
            now, now + VerifiedActorToken.MaxLifetime, null, [], [], signer.KeyId, NewTokenId(), click.Copy.Channel, click.Copy.MessageId,
            click.Card.Decision, click.Card.Option);
        return await MintAsync(actor, click.Card, click.Copy, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Verifies a portal ID token and mints a token for the requested action. <c>case.resume</c> always needs step-up, and so
    /// does a request that names a required authentication context: the ID token's <c>acrs</c> must contain that context
    /// (or the configured one when none is named).
    /// </summary>
    public async Task<MintResponse> MintForPortalAsync(PortalMintRequest request, CancellationToken cancellationToken = default)
    {
        IdentitySource source = request.Action is ActorActions.CaseResume or ActorActions.CaseRerun ? IdentitySource.Operator : IdentitySource.Portal;
        string requestHash = Sha256Hex(Encoding.UTF8.GetBytes(
            $"{request.IdToken}\n{request.Action}\n{request.Subject}\n{request.Nonce}\n{request.Decision}\n{request.Option}\n{request.RequiredAuthContext}"));
        if (!ActorActions.All.Contains(request.Action) || string.IsNullOrEmpty(request.Subject))
            return await RejectAsync(source, MintRejections.UnknownAction, null, null, requestHash, cancellationToken).ConfigureAwait(false);
        if ((request.Action == ActorActions.GateDecide) != (request.Decision is not null))
            return await RejectAsync(source, MintRejections.BadDecision, null, request.Subject, requestHash, cancellationToken).ConfigureAwait(false);
        if (request.Option is not null && (request.Action != ActorActions.GateDecide || !GateOptions.IsWellFormed(request.Option)))
            return await RejectAsync(source, MintRejections.BadOption, null, request.Subject, requestHash, cancellationToken).ConfigureAwait(false);

        PortalTokenCheck check = await portal.ValidateAsync(request.IdToken, cancellationToken).ConfigureAwait(false);
        if (!check.IsValid || check.Identity is not { } identity)
        {
            string reason = check.Reason == PortalTokenValidator.GuestReason ? MintRejections.IdentityRejected : MintRejections.BadSignature;
            return await RejectAsync(source, reason, null, request.Subject, requestHash, cancellationToken).ConfigureAwait(false);
        }

        DateTimeOffset now = time.GetUtcNow();
        bool stepUp = request.RequireStepUp || request.Action == ActorActions.CaseResume || request.RequiredAuthContext is not null;
        string authContext = request.RequiredAuthContext ?? portalOptions.StepUpAuthContext;
        // A blank required context never matches (fail closed), as in VerifiedActor.HasStepUpWithin.
        if (stepUp && (string.IsNullOrWhiteSpace(authContext) || !identity.HasStepUp(authContext, portalOptions.StepUpMaxAge, now)))
            return await RejectAsync(source, MintRejections.StepUpRequired, identity.Oid, request.Subject, requestHash, cancellationToken).ConfigureAwait(false);

        DirectoryResult who = await directory.ResolveEntraUserAsync(identity.Oid, cancellationToken).ConfigureAwait(false);
        if (!who.IsResolved)
            return await RejectAsync(source, MintRejections.IdentityRejected, null, request.Subject, requestHash, cancellationToken).ConfigureAwait(false);

        IReadOnlyList<ActorRole> roles = await directory.GetRolesAsync(identity.Oid, cancellationToken).ConfigureAwait(false);
        var actor = new VerifiedActor(identity.Oid, roles, request.Action, request.Subject, request.Nonce, requestHash, source, now,
            now + VerifiedActorToken.MaxLifetime, identity.AuthTime, identity.AuthMethods, identity.AuthContexts, signer.KeyId, NewTokenId(),
            Decision: request.Decision, Option: request.Option);
        return await MintAsync(actor, null, null, cancellationToken).ConfigureAwait(false);
    }

    private async Task<MintResponse> MintAsync(VerifiedActor actor, GateCardAction? card, CardCopy? copy, CancellationToken cancellationToken)
    {
        string token = await VerifiedActorToken.CreateAsync(actor, signer, cancellationToken).ConfigureAwait(false);
        await ledger.AppendAsync(Event($"signer:{actor.TokenId}", actor.EntraOid, "actor_token.minted", actor.Subject, actor.RequestSha256, actor.IssuedAt),
            cancellationToken).ConfigureAwait(false);
        SignerLog.Mints.Add(1, new(MetricLabels.Channel, actor.Source.ToString()), new(MetricLabels.Outcome, "minted"));
        SignerLog.TokenMinted(logger, actor.Action, actor.Source, IdHash(actor.EntraOid));
        return new MintResponse(token, null, actor.ExpiresAt, card, copy);
    }

    private async Task<MintResponse> RejectAsync(IdentitySource source, string reason, string? actorOid, string? subject, string requestHash,
        CancellationToken cancellationToken)
    {
        DateTimeOffset now = time.GetUtcNow();
        string actorId = actorOid ?? "unresolved";
        await ledger.AppendAsync(Event($"signer:reject:{requestHash}", actorId, $"actor_token.rejected.{reason}", subject, requestHash, now),
            cancellationToken).ConfigureAwait(false);
        SignerLog.Mints.Add(1, new(MetricLabels.Channel, source.ToString()), new(MetricLabels.Outcome, reason));
        SignerLog.MintRejected(logger, source, reason);
        if (actorOid is not null)
        {
            int count = rejections.Record(actorOid, now);
            if (rejections.IsAlert(count)) SignerLog.RejectionBurst(logger, count, IdHash(actorOid));
        }
        return MintResponse.Rejected(reason);
    }

    private LedgerEventInput Event(string eventKey, string actorId, string action, string? subject, string requestHash, DateTimeOffset at)
    {
        if (string.IsNullOrEmpty(options.Tenant)) throw new InvalidOperationException("AutoDev:ApprovalSigner:Tenant is not configured");
        string? caseId = WorkflowIds.TryParseCaseId(subject, out string? id) ? id : null;
        return new LedgerEventInput(options.Tenant, caseId, eventKey, actorId == "unresolved" ? ActorKind.System : ActorKind.Human, actorId, action,
            subject, requestHash, null, null, Activity.Current?.TraceId.ToHexString(), at, caseId is null ? LedgerEventClass.System : LedgerEventClass.Case);
    }

    private string IdHash(string entraOid) => Identifiers.ActorIdHash(_hashKey, entraOid);

    private static string NewTokenId() => "tok_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

    private static string Sha256Hex(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));
}
