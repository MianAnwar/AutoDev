using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;

namespace AutoDev.Contracts.Gates;

/// <summary>
/// One recorded decision (spec Section 11.3). Comments are inbox refs; the WORM <c>gate.decision</c> holds only refs,
/// hashes and the signed token.
/// </summary>
/// <param name="Actor">The verified actor; null only for clarification answers forwarded from the thread.</param>
/// <param name="ActorToken">The signed token, kept so the Governor can re-verify the decision.</param>
/// <param name="EffectiveRoles">The roles that counted for this decision: the gate snapshot's roles confirmed by the
/// token's live roles (<see cref="VerifiedActor.EffectiveRoles"/>; Requester and CaseOwner exempt). Quorum and role slots
/// use these when present (Section 8.5, review finding SEC-3); null on decisions recorded before they existed.</param>
public sealed record GateDecision(
    VerifiedActor? Actor,
    DecisionKind Decision,
    string? Option,
    InboxRef? CommentRef,
    DateTimeOffset At,
    string? ActorToken = null,
    decimal? NewCapUsd = null,
    IReadOnlyList<ActorRole>? EffectiveRoles = null)
{
    /// <summary>A clarification answer forwarded by <c>CaseWorkflow</c> (<c>SubmitAnswer</c> signal).</summary>
    public static GateDecision Answer(InboxRef answer, DateTimeOffset at) => new(null, DecisionKind.Answer, null, answer, at);
}
