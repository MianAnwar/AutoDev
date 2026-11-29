using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Security;

/// <summary>
/// The verified clicker behind a decision or command (spec Sections 4.6 and 8.5): minted only by
/// <c>autodev-approval-signer</c> after it verified the raw signed chat request or portal ID token itself.
/// </summary>
/// <param name="EntraOid">The Entra object ID (appears only in the ledger and <c>gate.decision</c>, never in logs).</param>
/// <param name="Roles">Group roles from live Entra membership at mint time.</param>
/// <param name="Action">An <see cref="ActorActions"/> value.</param>
/// <param name="Subject">What the token is bound to: the gate ID, case workflow ID or pause command ID.</param>
/// <param name="Nonce">The card nonce for gate actions.</param>
/// <param name="RequestSha256">SHA-256 of the raw signed request the signer verified.</param>
/// <param name="AuthTime">Portal sign-in time (<c>auth_time</c>), for step-up.</param>
/// <param name="AuthMethods"><c>amr</c> values.</param>
/// <param name="AuthContexts">Conditional Access authentication contexts (<c>acrs</c>).</param>
/// <param name="CardChannel">The chat channel of the clicked card copy (validated against <c>gate.cards[]</c>).</param>
/// <param name="CardMessageId">The Slack <c>ts</c> or Teams activity ID of the clicked card copy.</param>
/// <param name="Decision">The <c>dec</c> claim: the decision a <c>gate.decide</c> token authorizes (Approve, Reject,
/// RequestChanges, Answer, ...). Only <c>gate.decide</c> tokens carry it, so a click cannot be replayed as another decision.</param>
/// <param name="Option">The <c>opt</c> claim: the plan option (A, B or C) a <c>gate.decide</c> token approves. Only
/// <c>gate.decide</c> tokens carry it; it is required for an Approve on a PlanApproval gate, so approvals of different
/// options never count towards one quorum (review finding SEC-2).</param>
public sealed record VerifiedActor(
    string EntraOid,
    IReadOnlyList<ActorRole> Roles,
    string Action,
    string Subject,
    string? Nonce,
    string RequestSha256,
    IdentitySource Source,
    DateTimeOffset IssuedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? AuthTime,
    IReadOnlyList<string> AuthMethods,
    IReadOnlyList<string> AuthContexts,
    string KeyId,
    string TokenId,
    string? CardChannel = null,
    string? CardMessageId = null,
    DecisionKind? Decision = null,
    string? Option = null)
{
    /// <summary>True when the actor holds <paramref name="role"/>.</summary>
    public bool HasRole(ActorRole role) => Roles.Contains(role);

    /// <summary>True when the actor holds any of <paramref name="roles"/>.</summary>
    public bool HasAnyRole(IEnumerable<ActorRole> roles) => roles.Any(Roles.Contains);

    /// <summary>
    /// Step-up for High-tier gates (Section 8.4): an MFA sign-in that satisfied a Conditional Access authentication
    /// context within <paramref name="window"/> of <paramref name="now"/>. Any context counts; gates that name their
    /// context use the overload with <c>requiredAuthContext</c>.
    /// </summary>
    public bool HasStepUpWithin(TimeSpan window, DateTimeOffset now) => HasStepUpWithin(window, now, null);

    /// <summary>
    /// As <see cref="HasStepUpWithin(TimeSpan, DateTimeOffset)"/>, and when <paramref name="requiredAuthContext"/> is given
    /// the token's <c>acrs</c> must contain exactly that context (review finding SEC-7). An empty string never matches, so
    /// a gate with a blank context fails closed.
    /// </summary>
    public bool HasStepUpWithin(TimeSpan window, DateTimeOffset now, string? requiredAuthContext) =>
        AuthTime is { } at
        && at <= now + VerifiedActorToken.ClockSkew
        && now - at <= window
        && (requiredAuthContext is null ? AuthContexts.Count > 0 : AuthContexts.Contains(requiredAuthContext, StringComparer.Ordinal))
        && AuthMethods.Contains("mfa", StringComparer.Ordinal);

    /// <summary>
    /// The roles that count for a gate decision (Section 8.5, "both must pass"): the gate snapshot's
    /// <paramref name="snapshotRoles"/> that this token's live <see cref="Roles"/> still confirm. Contextual roles
    /// (<see cref="ActorRoleExtensions.IsContextual"/>: Requester, CaseOwner) are decided by object ID, not group
    /// membership, so they are exempt from the live check.
    /// </summary>
    public IReadOnlyList<ActorRole> EffectiveRoles(IReadOnlyList<ActorRole> snapshotRoles) =>
        [.. snapshotRoles.Where(role => role.IsContextual() || Roles.Contains(role)).Distinct()];
}
