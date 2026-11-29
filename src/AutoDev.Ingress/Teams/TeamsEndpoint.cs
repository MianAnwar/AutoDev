using AutoDev.Contracts;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using AutoDev.Data.Inbox;
using AutoDev.Edge.Security.Inbox;
using AutoDev.Edge.Security.Signer;
using AutoDev.Edge.Security.Verification;

namespace AutoDev.Ingress.Teams;

/// <summary>
/// <c>/api/messages</c> (spec Sections 3.1, 8.5 and 10.4): validates the Bot Connector JWT, the tenant, and drops activities
/// from bots; persists @AutoDev mentions and <c>Action.Execute</c> gate clicks (forwarded to the approval signer first).
/// </summary>
public static class TeamsEndpoint
{
    private const string Source = "teams";

    /// <summary>
    /// The invoke response for a gate click: an interim message while the decision is verified.
    /// VERIFY(spec §2.4): the <c>Action.Execute</c> response shape (message versus a refreshed card) and the invoke deadline.
    /// </summary>
    public static readonly object InvokeAck = new
    {
        statusCode = 200,
        type = "application/vnd.microsoft.activity.message",
        value = "Received. AutoDev is verifying your decision.",
    };

    /// <summary>Handles one activity.</summary>
    public static async Task<IResult> HandleAsync(HttpContext http, IngressPipeline pipeline, BotFrameworkTokenValidator tokens, TeamsOptions teams,
        CancellationToken ct)
    {
        byte[]? body = await Http.RawBody.ReadAsync(http.Request, pipeline.Options.TeamsMaxBytes, ct);
        if (body is null) return pipeline.Reject(Source, "too_large", StatusCodes.Status413PayloadTooLarge);
        TeamsActivity? activity = TeamsActivity.Parse(body);
        if (activity is null) return pipeline.Reject(Source, "malformed", StatusCodes.Status400BadRequest);
        string authorization = http.Request.Headers.Authorization.ToString();
        BotTokenCheck token = await tokens.ValidateAsync(authorization, activity.ServiceUrl, activity.ChannelId, ct);
        if (!token.IsValid) return pipeline.Reject(Source, token.Reason, StatusCodes.Status401Unauthorized);

        if (activity.TenantId is null || !teams.AllowedTenantIds.Contains(activity.TenantId, StringComparer.OrdinalIgnoreCase))
            return pipeline.Drop(Source, "not_allowlisted");
        if (activity.FromRole == "bot" || activity.FromId == activity.RecipientId) return pipeline.Drop(Source, "bot");
        if (activity.Id is null || activity.ConversationId is null) return pipeline.Drop(Source, "no_ids");

        string key = IdempotencyKeys.TeamsActivity(activity.TenantId, activity.Id);
        if (activity.IsGateAction) return await GateClickAsync(pipeline, activity, key, body, authorization, ct);

        if (activity.Type != "message" || !activity.MentionsRecipient) return pipeline.Drop(Source, "not_a_mention");
        if (activity.FromAadObjectId is null) return pipeline.Drop(Source, "no_aad_object_id");
        var routing = new InboxRouting
        {
            Kind = InboxRoutingKinds.ChatMessage,
            Platform = ChatPlatform.Teams,
            Workspace = activity.TenantId,
            Channel = activity.ConversationId,
            Thread = activity.ThreadId ?? activity.Id,
            MessageId = activity.Id,
            SenderId = activity.FromAadObjectId,
            Command = ChatCommands.Parse(activity.Text),
        };
        return await pipeline.PersistAsync(new InboxSubmission(pipeline.Tenant, key, Source, body, "application/json", routing), Results.Ok(), ct);
    }

    private static async Task<IResult> GateClickAsync(IngressPipeline pipeline, TeamsActivity activity, string key, byte[] body,
        string authorization, CancellationToken ct)
    {
        IResult ack = Results.Json(InvokeAck);
        if (await pipeline.IsDuplicateAsync(Source, key, ct)) return ack;
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Authorization"] = authorization };
        MintResponse mint = await pipeline.MintAsync(new ChatMintRequest(IdentitySource.Teams, Convert.ToBase64String(body), headers), Source, ct);
        var routing = new InboxRouting
        {
            Kind = InboxRoutingKinds.GateDecision,
            Platform = ChatPlatform.Teams,
            Workspace = activity.TenantId,
            Channel = activity.ConversationId,
            MessageId = activity.ReplyToId,
            SenderId = activity.FromAadObjectId,
            Card = mint.Card ?? activity.Card,
            SignerRejection = mint.Rejection,
            // Teams cards carry an Input.Text field: a Request changes click carries its comment in this body (spec Section 8.5).
            HasComment = activity.Card!.Decision == DecisionKind.RequestChanges,
        };
        // TODO(spec §8.5): a rejection should answer with a user-specific card; the interim message is sent either way.
        return await pipeline.PersistAsync(new InboxSubmission(pipeline.Tenant, key, Source, body, "application/json", routing,
            ActorToken: mint.ToInboxToken()), ack, ct);
    }
}
