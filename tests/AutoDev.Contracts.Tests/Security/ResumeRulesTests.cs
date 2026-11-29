using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;

namespace AutoDev.Contracts.Tests.Security;

/// <summary>Resume from K2 and above needs two distinct signed assertions: APO and SEC (spec Sections 8.2 and 8.7).</summary>
public sealed class ResumeRulesTests(SecurityFixture keys) : IClassFixture<SecurityFixture>
{
    private static readonly DateTimeOffset Now = SecurityFixture.Now;
    private const string Command = "pc-1";

    private Task<string> AssertionAsync(string oid, params ActorRole[] roles) =>
        VerifiedActorToken.CreateAsync(SecurityFixture.Actor(oid, roles, ActorActions.CaseResume, Command, null), keys.ApprovalSigner,
            TestContext.Current.CancellationToken);

    [Fact]
    public async Task K2_resumes_with_distinct_apo_and_sec()
    {
        var request = new ResumeRequest([await AssertionAsync("oid-lindqvist", ActorRole.AiPlatformOwner), await AssertionAsync("oid-haddad", ActorRole.SecurityChampion)], Command);

        ResumeDecision decision = ResumeRules.Evaluate(request, PauseLevel.K2, Command, keys.Keys, Now);

        Assert.True(decision.Satisfied);
        Assert.Equal(["oid-lindqvist", "oid-haddad"], decision.ActorOids);
    }

    [Fact]
    public async Task K2_rejects_one_person_holding_both_roles_or_a_missing_role()
    {
        string both = await AssertionAsync("oid-x", ActorRole.AiPlatformOwner, ActorRole.SecurityChampion);
        Assert.False(ResumeRules.Satisfied(new ResumeRequest([both, both], Command), PauseLevel.K2, Command, keys.Keys, Now));
        Assert.False(ResumeRules.Satisfied(new ResumeRequest([await AssertionAsync("oid-a", ActorRole.AiPlatformOwner),
            await AssertionAsync("oid-b", ActorRole.AiPlatformOwner)], Command), PauseLevel.K3, Command, keys.Keys, Now));
        Assert.False(ResumeRules.Satisfied(new ResumeRequest([await AssertionAsync("oid-a", ActorRole.AiPlatformOwner)], Command), PauseLevel.K2, Command, keys.Keys, Now));
    }

    [Fact]
    public async Task Assertions_must_be_valid_and_bound_to_the_pause_command()
    {
        string apo = await AssertionAsync("oid-a", ActorRole.AiPlatformOwner);
        string sec = await AssertionAsync("oid-b", ActorRole.SecurityChampion);

        Assert.False(ResumeRules.Satisfied(new ResumeRequest([apo, sec], "pc-other"), PauseLevel.K2, Command, keys.Keys, Now));
        Assert.False(ResumeRules.Satisfied(new ResumeRequest([apo, sec], Command), PauseLevel.K2, "pc-other", keys.Keys, Now));
        Assert.False(ResumeRules.Satisfied(new ResumeRequest([apo, sec], Command), PauseLevel.K2, Command, keys.Keys, Now.AddMinutes(10)));
        Assert.False(ResumeRules.Satisfied(new ResumeRequest([apo, sec], Command), PauseLevel.K2, Command, TrustedKeys.Empty, Now));
        string wrongAction = await VerifiedActorToken.CreateAsync(SecurityFixture.Actor("oid-b", [ActorRole.SecurityChampion], ActorActions.CaseCancel, Command, null),
            keys.ApprovalSigner, TestContext.Current.CancellationToken);
        Assert.False(ResumeRules.Satisfied(new ResumeRequest([apo, wrongAction], Command), PauseLevel.K2, Command, keys.Keys, Now));
    }

    [Fact]
    public async Task Operator_pause_resumes_with_one_platform_assertion()
    {
        Assert.True(ResumeRules.Satisfied(new ResumeRequest([await AssertionAsync("oid-osei", ActorRole.PlatformOnCall)], Command),
            PauseLevel.Operator, Command, keys.Keys, Now));
        Assert.False(ResumeRules.Satisfied(new ResumeRequest([await AssertionAsync("oid-dev", ActorRole.PlanApprover)], Command),
            PauseLevel.Operator, Command, keys.Keys, Now));
    }
}
