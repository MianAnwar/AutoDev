using AutoDev.Edge.Security.Signer;
using AutoDev.Edge.Security.Verification;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;

namespace AutoDev.ApprovalSigner.Minting;

/// <summary>A chat click the signer verified itself: who clicked (platform IDs), which card and which copy.</summary>
/// <param name="UserId">The Slack user ID, or the Teams <c>aadObjectId</c>.</param>
/// <param name="TeamId">The Slack workspace; null for Teams.</param>
public sealed record VerifiedClick(IdentitySource Source, string? TeamId, string UserId, GateCardAction Card, CardCopy Copy);

/// <summary>The result of verifying a raw chat click.</summary>
public sealed record ClickVerification(VerifiedClick? Click, string? Rejection, GateCardAction? Card = null)
{
    internal static ClickVerification Rejected(string reason, GateCardAction? card = null) => new(null, reason, card);
}

/// <summary>
/// Verifies a raw signed chat click itself (spec Sections 4.6 and 8.5): Slack v0 signature and allowlists, or the Bot
/// Connector JWT, tenant and <c>Action.Execute</c> payload. The card, clicker and copy are read from the verified body,
/// never from the caller.
/// </summary>
public sealed class ChatClickVerifier(SlackOptions slack, TeamsOptions teams, BotFrameworkTokenValidator botTokens, TimeProvider time)
{
    /// <summary>Verifies a Slack interactivity request.</summary>
    public ClickVerification VerifySlack(byte[] rawBody, IReadOnlyDictionary<string, string> headers)
    {
        SignatureCheck check = SlackRequestSignature.Verify(slack.SigningSecretBytes(), Header(headers, SlackRequestSignature.TimestampHeader),
            Header(headers, SlackRequestSignature.SignatureHeader), rawBody, time.GetUtcNow());
        if (check != SignatureCheck.Valid) return ClickVerification.Rejected(MintRejections.BadSignature);

        SlackInteraction? interaction = SlackInteraction.Parse(rawBody);
        if (interaction is null) return ClickVerification.Rejected(MintRejections.MalformedRequest);
        if (!slack.IsAllowedSource(interaction.AppId, interaction.TeamId, interaction.EnterpriseId))
            return ClickVerification.Rejected(MintRejections.NotAllowlisted);
        if (!interaction.IsGateInteraction || interaction.UserId is null || interaction.TeamId is null || interaction.Channel is null
            || interaction.MessageTs is null)
            return ClickVerification.Rejected(MintRejections.NotAGateAction);

        var copy = new CardCopy(ChatPlatform.Slack, interaction.Channel, interaction.MessageTs);
        return new ClickVerification(new VerifiedClick(IdentitySource.Slack, interaction.TeamId, interaction.UserId, interaction.Card!, copy), null);
    }

    /// <summary>Verifies a Teams <c>Action.Execute</c> invoke.</summary>
    public async Task<ClickVerification> VerifyTeamsAsync(byte[] rawBody, IReadOnlyDictionary<string, string> headers, CancellationToken cancellationToken)
    {
        TeamsActivity? activity = TeamsActivity.Parse(rawBody);
        if (activity is null) return ClickVerification.Rejected(MintRejections.MalformedRequest);
        BotTokenCheck token = await botTokens.ValidateAsync(Header(headers, "Authorization"), activity.ServiceUrl, activity.ChannelId, cancellationToken)
            .ConfigureAwait(false);
        if (!token.IsValid) return ClickVerification.Rejected(MintRejections.BadSignature);
        if (activity.TenantId is null || !teams.AllowedTenantIds.Contains(activity.TenantId, StringComparer.OrdinalIgnoreCase))
            return ClickVerification.Rejected(MintRejections.NotAllowlisted);
        if (!activity.IsGateAction || activity.FromAadObjectId is null || activity.ConversationId is null || activity.ReplyToId is null)
            return ClickVerification.Rejected(MintRejections.NotAGateAction);

        var copy = new CardCopy(ChatPlatform.Teams, activity.ConversationId, activity.ReplyToId);
        return new ClickVerification(new VerifiedClick(IdentitySource.Teams, null, activity.FromAadObjectId, activity.Card!, copy), null);
    }

    private static string? Header(IReadOnlyDictionary<string, string> headers, string name) =>
        headers.FirstOrDefault(h => string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase)).Value;
}
