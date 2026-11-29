using AutoDev.Contracts;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using AutoDev.Data.Inbox;
using AutoDev.Edge.Security.Inbox;
using AutoDev.Edge.Security.Signer;
using AutoDev.Edge.Security.Verification;

namespace AutoDev.Ingress.Slack;

/// <summary>
/// <c>/slack/events</c> and <c>/slack/interactivity</c> (spec Sections 3.1, 3.3, 8.5 and 10.4). Each request is verified
/// (v0 signature, 5-minute window, app and workspace allowlists, AutoDev's own and unlisted bots dropped), persisted and
/// acknowledged well inside Slack's 3 s. Retries (<c>X-Slack-Retry-Num</c>) hit the same inbox key and are acknowledged
/// without a second write.
/// </summary>
public static class SlackEndpoints
{
    private const string Source = "slack";

    /// <summary>Events API: <c>url_verification</c> and <c>app_mention</c> callbacks.</summary>
    public static async Task<IResult> EventsAsync(HttpContext http, IngressPipeline pipeline, SlackOptions slack, TimeProvider time, CancellationToken ct)
    {
        byte[]? body = await Http.RawBody.ReadAsync(http.Request, pipeline.Options.SlackMaxBytes, ct);
        if (body is null) return pipeline.Reject(Source, "too_large", StatusCodes.Status413PayloadTooLarge);
        SignatureCheck check = Verify(http, slack, body, time);
        if (check != SignatureCheck.Valid) return pipeline.Reject(Source, check.ToString(), StatusCodes.Status401Unauthorized);

        SlackEventCallback? callback = SlackEventCallback.Parse(body);
        if (callback is null) return pipeline.Reject(Source, "malformed", StatusCodes.Status400BadRequest);
        if (callback.Type == "url_verification") return Results.Json(new { challenge = callback.Challenge });
        if (callback.Type != "event_callback" || callback.EventId is null || callback.TeamId is null) return pipeline.Drop(Source, "not_an_event");
        if (!slack.IsAllowedSource(callback.AppId, callback.TeamId, callback.EnterpriseId)) return pipeline.Drop(Source, "not_allowlisted");
        if (slack.IsDroppedBot(callback.BotId, callback.EventAppId, callback.User)) return pipeline.Drop(Source, "bot");
        // Mention-only scopes (D18): an app_mention is the only event that opens or feeds a case.
        if (callback.EventType != "app_mention" || callback.User is null || callback.Channel is null || callback.Ts is null)
            return pipeline.Drop(Source, "not_a_mention");

        string key = IdempotencyKeys.SlackEvent(callback.TeamId, callback.EventId);
        var routing = new InboxRouting
        {
            Kind = InboxRoutingKinds.ChatMessage,
            Platform = ChatPlatform.Slack,
            Workspace = callback.TeamId,
            Channel = callback.Channel,
            Thread = callback.ThreadTs ?? callback.Ts,
            MessageId = callback.Ts,
            SenderId = callback.User,
            Command = ChatCommands.Parse(callback.Text),
        };
        return await pipeline.PersistAsync(new InboxSubmission(pipeline.Tenant, key, Source, body, "application/json", routing), Results.Ok(), ct);
    }

    /// <summary>
    /// Interactivity: gate buttons (forwarded to the approval signer, then persisted with the minted token) and the Request
    /// changes comment modal (opened synchronously with the click's <c>trigger_id</c>; its submission is the decision).
    /// </summary>
    public static async Task<IResult> InteractivityAsync(HttpContext http, IngressPipeline pipeline, SlackOptions slack, ISlackModalOpener modals,
        TimeProvider time, ILogger<IngressPipeline> logger, CancellationToken ct)
    {
        byte[]? body = await Http.RawBody.ReadAsync(http.Request, pipeline.Options.SlackMaxBytes, ct);
        if (body is null) return pipeline.Reject(Source, "too_large", StatusCodes.Status413PayloadTooLarge);
        SignatureCheck check = Verify(http, slack, body, time);
        if (check != SignatureCheck.Valid) return pipeline.Reject(Source, check.ToString(), StatusCodes.Status401Unauthorized);

        SlackInteraction? interaction = SlackInteraction.Parse(body);
        if (interaction is null) return pipeline.Reject(Source, "malformed", StatusCodes.Status400BadRequest);
        if (!slack.IsAllowedSource(interaction.AppId, interaction.TeamId, interaction.EnterpriseId)) return pipeline.Drop(Source, "not_allowlisted");
        if (!interaction.IsGateInteraction || interaction.TeamId is null || interaction.UserId is null || interaction.Channel is null
            || interaction.MessageTs is null || interaction.ActionId is null || interaction.ActionTs is null)
            return pipeline.Drop(Source, "not_a_gate_action");

        bool submission = interaction.Type == SlackInteraction.ViewSubmission;
        IResult ack = submission ? Results.Json(new { response_action = "clear" }) : Results.Ok();
        GateCardAction card = interaction.Card!;
        if (!submission && card.Decision == DecisionKind.RequestChanges)
        {
            if (interaction.TriggerId is null) return pipeline.Drop(Source, "no_trigger");
            try
            {
                await modals.OpenCommentModalAsync(interaction.TriggerId, new ModalMetadata(card, interaction.Channel, interaction.MessageTs), ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                IngressLog.ModalFailed(logger, e.GetType().Name);
            }
            return pipeline.Drop(Source, "comment_modal_opened");
        }

        string key = IdempotencyKeys.SlackInteraction(interaction.TeamId, interaction.MessageTs, interaction.ActionId, interaction.ActionTs, interaction.UserId);
        if (await pipeline.IsDuplicateAsync(Source, key, ct)) return ack;

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [SlackRequestSignature.SignatureHeader] = http.Request.Headers[SlackRequestSignature.SignatureHeader].ToString(),
            [SlackRequestSignature.TimestampHeader] = http.Request.Headers[SlackRequestSignature.TimestampHeader].ToString(),
        };
        MintResponse mint = await pipeline.MintAsync(new ChatMintRequest(IdentitySource.Slack, Convert.ToBase64String(body), headers), Source, ct);
        var routing = new InboxRouting
        {
            Kind = InboxRoutingKinds.GateDecision,
            Platform = ChatPlatform.Slack,
            Workspace = interaction.TeamId,
            Channel = interaction.Channel,
            MessageId = interaction.MessageTs,
            SenderId = interaction.UserId,
            Card = mint.Card ?? card,
            SignerRejection = mint.Rejection,
            HasComment = submission,
        };
        // TODO(spec §8.5): a signer rejection should also reach the clicker as an ephemeral notice (G2 PostPrivateNotice).
        return await pipeline.PersistAsync(new InboxSubmission(pipeline.Tenant, key, Source, body, "application/x-www-form-urlencoded", routing,
            ActorToken: mint.ToInboxToken()), ack, ct);
    }

    private static SignatureCheck Verify(HttpContext http, SlackOptions slack, byte[] body, TimeProvider time) =>
        SlackRequestSignature.Verify(slack.SigningSecretBytes(), http.Request.Headers[SlackRequestSignature.TimestampHeader].FirstOrDefault(),
            http.Request.Headers[SlackRequestSignature.SignatureHeader].FirstOrDefault(), body, time.GetUtcNow());
}
