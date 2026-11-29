using System.Net;
using AutoDev.Contracts;

namespace AutoDev.Activities.Integrations.Chat;

/// <summary>
/// Maps Slack error codes and Teams HTTP statuses to the Section 10.6 chat error types: <c>ChatAuth</c>,
/// <c>ChannelNotFound</c>, <c>ChannelArchived</c>, <c>NotInChannel</c> and <c>MessageNotFound</c> are non-retryable;
/// rate limits and server errors retry.
/// </summary>
public static class ChatErrors
{
    /// <summary>The retryable type for transient chat failures.</summary>
    public const string Transient = "ChatUnavailable";

    private static readonly HashSet<string> SlackAuth = new(StringComparer.Ordinal)
    {
        "invalid_auth", "not_authed", "account_inactive", "token_revoked", "token_expired", "no_permission", "missing_scope",
        "not_allowed_token_type", "ekm_access_denied", "team_access_not_granted", "access_denied",
    };

    /// <summary>The exception for a Slack API error code.</summary>
    public static ChatDeliveryException FromSlack(string? errorCode, Exception? inner = null) => errorCode switch
    {
        _ when errorCode is not null && SlackAuth.Contains(errorCode) => new(ErrorTypes.ChatAuth, false, null, inner),
        "channel_not_found" or "user_not_found" or "user_not_visible" => new(ErrorTypes.ChannelNotFound, false, null, inner),
        "is_archived" => new(ErrorTypes.ChannelArchived, false, null, inner),
        "not_in_channel" or "restricted_action" or "cannot_dm_bot" => new(ErrorTypes.NotInChannel, false, null, inner),
        "message_not_found" or "cant_update_message" => new(ErrorTypes.MessageNotFound, false, null, inner),
        "ratelimited" or "rate_limited" => new(ErrorTypes.RateLimited, true, TimeSpan.FromSeconds(30), inner),
        _ => new(Transient, true, null, inner),
    };

    /// <summary>The exception for a Teams (Bot Connector) HTTP status, given whether an existing activity was addressed.</summary>
    // VERIFY(spec §2.4): the Bot Connector's error bodies for archived teams, removed bots and deleted activities; until
    // confirmed, 403 maps to NotInChannel when the bot was removed and 404 to MessageNotFound on edits.
    public static ChatDeliveryException FromTeams(HttpStatusCode? status, bool addressedActivity, Exception? inner = null) => status switch
    {
        HttpStatusCode.Unauthorized => new(ErrorTypes.ChatAuth, false, null, inner),
        HttpStatusCode.Forbidden => new(ErrorTypes.NotInChannel, false, null, inner),
        HttpStatusCode.NotFound => new(addressedActivity ? ErrorTypes.MessageNotFound : ErrorTypes.ChannelNotFound, false, null, inner),
        HttpStatusCode.Gone => new(ErrorTypes.ChannelArchived, false, null, inner),
        HttpStatusCode.TooManyRequests => new(ErrorTypes.RateLimited, true, TimeSpan.FromSeconds(30), inner),
        _ => new(Transient, true, null, inner),
    };
}
