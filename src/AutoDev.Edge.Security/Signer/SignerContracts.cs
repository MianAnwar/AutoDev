using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using AutoDev.Data.Inbox;

namespace AutoDev.Edge.Security.Signer;

/// <summary>
/// A raw signed chat interaction forwarded unchanged (spec Sections 4.6 and 8.5): the exact body bytes plus the headers
/// that authenticate them (Slack <c>X-Slack-Signature</c> and <c>X-Slack-Request-Timestamp</c>; Teams
/// <c>Authorization</c>). The signer derives the gate, nonce, clicker and card copy from the verified body itself.
/// </summary>
public sealed record ChatMintRequest(IdentitySource Source, string RawBodyBase64, IReadOnlyDictionary<string, string> Headers);

/// <summary>
/// A portal request (spec Section 8.5): the user's Entra ID token and what the token is for. Step-up is required for
/// gates whose <c>GateView.RequiresStepUp</c> is set, kill-switch resume and break-glass.
/// </summary>
/// <param name="Subject">The gate ID, the case workflow ID, or the pause command ID for <c>case.resume</c>.</param>
/// <param name="Decision">For <c>gate.decide</c> only, and required there: the decision the user submitted, minted as the
/// token's <c>dec</c> claim so the token cannot be used for another decision (spec Section 4.6).</param>
/// <param name="Option">For <c>gate.decide</c> only: the plan option the form submitted, minted as the token's <c>opt</c>
/// claim so the approval counts only for that option (review finding SEC-2).</param>
/// <param name="RequiredAuthContext">The Conditional Access authentication context the step-up must satisfy: the gate's
/// <c>GateView.RequiredAuthContext</c>. Null means the signer's configured context. Naming one implies step-up, and the
/// signer requires the ID token's <c>acrs</c> to contain it (review finding SEC-7).</param>
public sealed record PortalMintRequest(string IdToken, string Action, string Subject, string? Nonce, bool RequireStepUp, DecisionKind? Decision = null,
    string? Option = null, string? RequiredAuthContext = null);

/// <summary>The shape of a plan option (<c>opt</c> claim) the signer will mint: 1 to 16 ASCII letters or digits, for example <c>A</c>.</summary>
public static class GateOptions
{
    /// <summary>The longest option accepted.</summary>
    public const int MaxLength = 16;

    /// <summary>True for an option the signer may mint; false for blank, long or non-alphanumeric values.</summary>
    public static bool IsWellFormed(string? option) =>
        option is { Length: > 0 and <= MaxLength } && option.All(char.IsAsciiLetterOrDigit);
}

/// <summary>The signer's answer: a <c>VerifiedActor</c> token, or a stable rejection code.</summary>
/// <param name="Card">For chat clicks: the card action read from the verified body.</param>
/// <param name="CardCopy">For chat clicks: the clicked copy (channel and message), to match <c>gate.cards[]</c>.</param>
public sealed record MintResponse(string? Token, string? Rejection, DateTimeOffset? ExpiresAt = null, GateCardAction? Card = null, CardCopy? CardCopy = null)
{
    /// <summary>A rejection.</summary>
    public static MintResponse Rejected(string reason, GateCardAction? card = null, CardCopy? copy = null) => new(null, reason, null, card, copy);

    /// <summary>The token for the inbox row's <c>actor_token</c> column; null when nothing was minted or the expiry is missing.</summary>
    public InboxActorToken? ToInboxToken() => Token is { } token && ExpiresAt is { } expiresAt ? new InboxActorToken(token, expiresAt) : null;
}

/// <summary>Stable rejection codes returned by the signer (also the ledger <c>object_ref</c> suffix and log reason).</summary>
public static class MintRejections
{
    public const string BadSignature = "bad_signature";
    public const string NotAllowlisted = "not_allowlisted";
    public const string MalformedRequest = "malformed_request";
    public const string NotAGateAction = "not_a_gate_action";
    public const string IdentityRejected = "identity_rejected";
    public const string StepUpRequired = "step_up_required";
    public const string UnknownAction = "unknown_action";
    public const string SignerUnavailable = "signer_unavailable";

    /// <summary>A portal <c>gate.decide</c> request without a decision, or a decision on any other action.</summary>
    public const string BadDecision = "bad_decision";

    /// <summary>A malformed plan option (see <see cref="GateOptions"/>), or an option on any action but <c>gate.decide</c>.</summary>
    public const string BadOption = "bad_option";
}
