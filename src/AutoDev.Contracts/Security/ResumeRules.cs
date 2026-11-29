using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Security;

/// <summary>Outcome of <see cref="ResumeRules.Evaluate"/>.</summary>
/// <param name="Reason">A stable reason code, safe to log.</param>
public sealed record ResumeDecision(bool Satisfied, string Reason, IReadOnlyList<string> ActorOids);

/// <summary>
/// Who may lift a pause (spec Sections 4.4, 8.2 and 8.7). From K2 and above, the <c>Resume</c> validator requires two
/// distinct signed assertions, one from the AI Platform Owner and one from Security. Below K2 (an operator pause), one
/// assertion from platform on-call, the APO or SEC suffices. Every assertion is a <c>VerifiedActor</c> token for
/// <see cref="ActorActions.CaseResume"/> bound to the pause command being lifted.
/// </summary>
public static class ResumeRules
{
    /// <summary>Roles that may resume an operator pause.</summary>
    public static IReadOnlyList<ActorRole> SinglePersonRoles { get; } =
        [ActorRole.PlatformOnCall, ActorRole.AiPlatformOwner, ActorRole.SecurityChampion];

    /// <summary>True when <paramref name="request"/> may resume a pause at <paramref name="level"/>.</summary>
    public static bool Satisfied(ResumeRequest request, PauseLevel level, string pauseCommandId, TrustedKeys keys, DateTimeOffset now) =>
        Evaluate(request, level, pauseCommandId, keys, now).Satisfied;

    /// <summary>Evaluates the rule and reports why it holds or fails.</summary>
    public static ResumeDecision Evaluate(ResumeRequest request, PauseLevel level, string pauseCommandId, TrustedKeys keys, DateTimeOffset now)
    {
        if (request.PauseCommandId != pauseCommandId) return new(false, "wrong_pause_command", []);
        var actors = new List<VerifiedActor>();
        foreach (string token in request.AssertionTokens)
        {
            if (VerifiedActorToken.TryVerifyBound(token, keys, now, ActorActions.CaseResume, pauseCommandId, null, out VerifiedActor? actor, out _))
                actors.Add(actor);
        }
        if (actors.Count == 0) return new(false, "no_valid_assertion", []);

        if (level < PauseLevel.K2)
        {
            VerifiedActor? one = actors.FirstOrDefault(a => a.HasAnyRole(SinglePersonRoles));
            return one is null ? new(false, "missing_role", []) : new(true, "ok", [one.EntraOid]);
        }

        foreach (VerifiedActor apo in actors.Where(a => a.HasRole(ActorRole.AiPlatformOwner)))
        {
            VerifiedActor? sec = actors.FirstOrDefault(a => a.HasRole(ActorRole.SecurityChampion) && a.EntraOid != apo.EntraOid);
            if (sec is not null) return new(true, "ok", [apo.EntraOid, sec.EntraOid]);
        }
        return new(false, "needs_distinct_apo_and_sec", []);
    }
}
