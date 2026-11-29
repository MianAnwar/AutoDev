using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Security;

/// <summary>
/// <c>VerifiedActor</c> tokens (spec Sections 4.6 and 8.5): ES256 JWS with type <see cref="TokenType"/>, valid at most
/// 5 minutes, bound to an action, a subject and (for gates) a nonce, the decision (<c>dec</c>) and the plan option
/// (<c>opt</c>), embedding the hash of the raw signed request. Verification is pure and deterministic: keys and
/// <c>now</c> are inputs, so it is safe inside Update validators.
/// </summary>
public static class VerifiedActorToken
{
    /// <summary>JWS <c>typ</c> for actor tokens; envelopes and other tokens use different types.</summary>
    public const string TokenType = "autodev-actor+jwt";

    /// <summary>Maximum token lifetime (Section 4.6: valid 5 minutes).</summary>
    public static readonly TimeSpan MaxLifetime = TimeSpan.FromMinutes(5);

    /// <summary>Tolerated clock skew between the signer and <c>Workflow.UtcNow</c>, applied to <c>iat</c> only.</summary>
    public static readonly TimeSpan ClockSkew = TimeSpan.FromSeconds(60);

    /// <summary>Mints a token. Production signing happens only in <c>autodev-approval-signer</c>.</summary>
    public static Task<string> CreateAsync(VerifiedActor actor, ITokenSigner signer, CancellationToken cancellationToken = default)
    {
        if (signer.Purpose != KeyPurpose.ActorToken) throw new ArgumentException("Signer key is not an actor-token key", nameof(signer));
        if (actor.ExpiresAt <= actor.IssuedAt || actor.ExpiresAt - actor.IssuedAt > MaxLifetime)
            throw new ArgumentException("Token lifetime must be positive and at most 5 minutes", nameof(actor));
        if (!ActorActions.All.Contains(actor.Action)) throw new ArgumentException("Unknown action", nameof(actor));
        if (actor.Decision is not null && actor.Action != ActorActions.GateDecide)
            throw new ArgumentException("Only gate.decide tokens carry a decision", nameof(actor));
        if (actor.Option is not null && actor.Action != ActorActions.GateDecide)
            throw new ArgumentException("Only gate.decide tokens carry an option", nameof(actor));
        if (actor.Option is not null && string.IsNullOrWhiteSpace(actor.Option))
            throw new ArgumentException("An option claim must not be blank", nameof(actor));
        return CompactJws.SignAsync(TokenType, Claims.From(actor), signer, cancellationToken);
    }

    /// <summary>Verifies signature, key purpose and lifetime at <paramref name="now"/>; null when invalid.</summary>
    public static VerifiedActor? Verify(string? token, TrustedKeys keys, DateTimeOffset now) =>
        TryVerify(token, keys, now, out VerifiedActor? actor, out _) ? actor : null;

    /// <summary>Verifies and also checks the action, subject and (when given) nonce binding; null when invalid.</summary>
    public static VerifiedActor? VerifyBound(string? token, TrustedKeys keys, DateTimeOffset now, string action, string subject, string? nonce = null) =>
        TryVerifyBound(token, keys, now, action, subject, nonce, out VerifiedActor? actor, out _) ? actor : null;

    /// <summary>
    /// Verifies a <c>gate.decide</c> token for <paramref name="gateId"/> and <paramref name="nonce"/> whose <c>dec</c> claim
    /// is exactly <paramref name="decision"/> (Section 4.6). A token without <c>dec</c> is rejected with
    /// <see cref="TokenRejection.WrongDecision"/>, so a click can never be submitted as a different decision.
    /// </summary>
    public static bool TryVerifyDecision(string? token, TrustedKeys keys, DateTimeOffset now, string gateId, string nonce, DecisionKind decision,
        [NotNullWhen(true)] out VerifiedActor? actor, out TokenRejection rejection)
    {
        if (!TryVerifyBound(token, keys, now, ActorActions.GateDecide, gateId, nonce, out actor, out rejection)) return false;
        if (actor.Decision == decision) return true;
        actor = null;
        rejection = TokenRejection.WrongDecision;
        return false;
    }

    /// <summary>
    /// As <see cref="TryVerifyDecision(string?, TrustedKeys, DateTimeOffset, string, string, DecisionKind, out VerifiedActor?, out TokenRejection)"/>,
    /// plus the option binding (review finding SEC-2): when the token carries <c>opt</c>, it must equal
    /// <paramref name="option"/> exactly; when <see cref="RequiresOption"/> holds for <paramref name="gateKind"/> and
    /// <paramref name="decision"/> (an Approve on a PlanApproval gate), the token must carry <c>opt</c>. Either failure is
    /// <see cref="TokenRejection.WrongOption"/>. Tokens minted before <c>opt</c> existed still verify for every other decision.
    /// </summary>
    public static bool TryVerifyDecision(string? token, TrustedKeys keys, DateTimeOffset now, string gateId, string nonce, DecisionKind decision,
        string? option, GateKind gateKind, [NotNullWhen(true)] out VerifiedActor? actor, out TokenRejection rejection)
    {
        if (!TryVerifyDecision(token, keys, now, gateId, nonce, decision, out actor, out rejection)) return false;
        bool bound = actor.Option is null
            ? !RequiresOption(gateKind, decision)
            : string.Equals(actor.Option, option, StringComparison.Ordinal);
        if (bound) return true;
        actor = null;
        rejection = TokenRejection.WrongOption;
        return false;
    }

    /// <summary>True when a <c>gate.decide</c> token for <paramref name="decision"/> on a <paramref name="gateKind"/> gate must carry <c>opt</c>.</summary>
    public static bool RequiresOption(GateKind gateKind, DecisionKind decision) =>
        gateKind == GateKind.PlanApproval && decision == DecisionKind.Approve;

    /// <summary>Verifies and reports why a token was rejected.</summary>
    public static bool TryVerify(string? token, TrustedKeys keys, DateTimeOffset now,
        [NotNullWhen(true)] out VerifiedActor? actor, out TokenRejection rejection)
    {
        actor = null;
        if (string.IsNullOrEmpty(token))
        {
            rejection = TokenRejection.Missing;
            return false;
        }
        var parsed = CompactJws.Read<Claims>(token);
        if (parsed is null || !parsed.Payload.IsComplete())
        {
            rejection = TokenRejection.Malformed;
            return false;
        }
        rejection = CompactJws.VerifySignature(parsed, TokenType, KeyPurpose.ActorToken, keys, now);
        if (rejection != TokenRejection.None) return false;

        VerifiedActor candidate = parsed.Payload.ToActor(parsed.Header.Kid!);
        if (candidate.ExpiresAt - candidate.IssuedAt > MaxLifetime || candidate.ExpiresAt <= candidate.IssuedAt)
            rejection = TokenRejection.LifetimeTooLong;
        else if (candidate.IssuedAt > now + ClockSkew)
            rejection = TokenRejection.NotYetValid;
        else if (now >= candidate.ExpiresAt)
            rejection = TokenRejection.Expired;
        if (rejection != TokenRejection.None) return false;

        actor = candidate;
        return true;
    }

    /// <summary>As <see cref="TryVerify"/>, plus the action, subject and nonce binding.</summary>
    public static bool TryVerifyBound(string? token, TrustedKeys keys, DateTimeOffset now, string action, string subject, string? nonce,
        [NotNullWhen(true)] out VerifiedActor? actor, out TokenRejection rejection)
    {
        if (!TryVerify(token, keys, now, out actor, out rejection)) return false;
        rejection = actor.Action != action ? TokenRejection.WrongAction
            : actor.Subject != subject ? TokenRejection.WrongSubject
            : nonce is not null && actor.Nonce != nonce ? TokenRejection.WrongNonce
            : TokenRejection.None;
        if (rejection == TokenRejection.None) return true;
        actor = null;
        return false;
    }

    /// <summary>
    /// Reads the claims without verifying. Use only in an Update handler whose validator already verified the token:
    /// validators do not run on replay, so the handler must not depend on <c>now</c>.
    /// </summary>
    public static VerifiedActor Read(string token)
    {
        var parsed = CompactJws.Read<Claims>(token);
        if (parsed is null || !parsed.Payload.IsComplete()) throw new FormatException("Malformed actor token");
        return parsed.Payload.ToActor(parsed.Header.Kid ?? "");
    }

    /// <summary>JWT-style claim names; times are Unix seconds.</summary>
    internal sealed record Claims(
        [property: JsonPropertyName("oid")] string? Oid,
        [property: JsonPropertyName("roles")] IReadOnlyList<ActorRole>? Roles,
        [property: JsonPropertyName("act")] string? Act,
        [property: JsonPropertyName("sub")] string? Sub,
        [property: JsonPropertyName("nonce")] string? Nonce,
        [property: JsonPropertyName("rqh")] string? Rqh,
        [property: JsonPropertyName("src")] IdentitySource Src,
        [property: JsonPropertyName("iat")] long Iat,
        [property: JsonPropertyName("exp")] long Exp,
        [property: JsonPropertyName("auth_time")] long? AuthTime,
        [property: JsonPropertyName("amr")] IReadOnlyList<string>? Amr,
        [property: JsonPropertyName("acrs")] IReadOnlyList<string>? Acrs,
        [property: JsonPropertyName("jti")] string? Jti,
        [property: JsonPropertyName("card_ch")] string? CardChannel,
        [property: JsonPropertyName("card_id")] string? CardMessageId,
        [property: JsonPropertyName("dec")] DecisionKind? Dec = null,
        [property: JsonPropertyName("opt")] string? Opt = null)
    {
        public static Claims From(VerifiedActor a) => new(a.EntraOid, a.Roles, a.Action, a.Subject, a.Nonce, a.RequestSha256, a.Source,
            a.IssuedAt.ToUnixTimeSeconds(), a.ExpiresAt.ToUnixTimeSeconds(), a.AuthTime?.ToUnixTimeSeconds(), a.AuthMethods,
            a.AuthContexts, a.TokenId, a.CardChannel, a.CardMessageId, a.Decision, a.Option);

        // A decision or option claim on any other action is malformed: only gate.decide binds them. A blank option is too.
        public bool IsComplete() => !string.IsNullOrEmpty(Oid) && Roles is not null && !string.IsNullOrEmpty(Act)
            && !string.IsNullOrEmpty(Sub) && !string.IsNullOrEmpty(Rqh) && !string.IsNullOrEmpty(Jti) && Exp > 0 && Iat > 0
            && (Dec is null || Act == ActorActions.GateDecide)
            && (Opt is null || (Act == ActorActions.GateDecide && !string.IsNullOrWhiteSpace(Opt)));

        public VerifiedActor ToActor(string keyId) => new(Oid!, Roles!, Act!, Sub!, Nonce, Rqh!, Src,
            DateTimeOffset.FromUnixTimeSeconds(Iat), DateTimeOffset.FromUnixTimeSeconds(Exp),
            AuthTime is { } t ? DateTimeOffset.FromUnixTimeSeconds(t) : null, Amr ?? [], Acrs ?? [], keyId, Jti!, CardChannel, CardMessageId, Dec, Opt);
    }
}
