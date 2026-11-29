using System.Text.Json;
using System.Text.Json.Nodes;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Tests.Support;

namespace AutoDev.Contracts.Tests.Gates;

/// <summary>Gate snapshot helpers (spec Sections 4.6 and 8.4).</summary>
public sealed class GateSpecTests
{
    [Fact]
    public void Reassign_adds_codeowners_as_plan_approvers_only_and_issues_a_new_nonce()
    {
        GateSpec spec = Samples.Gate;
        // The roles in the request are caller input (finding SEC-5): an added person gets PlanApprover and nothing else.
        GateSpec reassigned = spec.Reassigned(
            [new EligibleApprover("oid-larsen", [ActorRole.TechLead, ActorRole.Director]), new EligibleApprover("oid-chen", [ActorRole.EngineeringManager])],
            Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e"));

        Assert.Equal("0f8fad5bd9cb469fa16570867728950e", reassigned.Nonce);
        Assert.True(reassigned.TryGetRoles("oid-larsen", out var larsen));
        Assert.Equal([ActorRole.PlanApprover], larsen);
        Assert.True(reassigned.TryGetRoles("oid-chen", out var chen));
        Assert.Equal([ActorRole.PlanApprover, ActorRole.TechLead], chen);
        Assert.Equal([ActorRole.PlanApprover], GateSpec.ReassignedRoles);
        Assert.Equal("nonce-1", spec.Nonce);
        Assert.True(spec.HoldsRequiredRole(chen));
        Assert.False(spec.HoldsRequiredRole([ActorRole.Reviewer]));
        Assert.True(spec.Allows(DecisionKind.RequestChanges));
        Assert.False(spec.Allows(DecisionKind.GrantAttempts));
    }

    [Fact]
    public void Review_fix_members_default_to_the_old_behaviour_and_survive_json()
    {
        GateSpec bare = Samples.Gate with { CodeownerOids = [], EngineeringManagerOids = [] };
        Assert.Null(bare.RequiredAuthContext);

        // A spec serialized before the members existed reads back with safe defaults: nobody can be reassigned.
        var json = JsonNode.Parse(JsonSerializer.Serialize(Samples.Gate))!.AsObject();
        Assert.True(json.Remove(nameof(GateSpec.CodeownerOids)) && json.Remove(nameof(GateSpec.EngineeringManagerOids)));
        GateSpec old = JsonSerializer.Deserialize<GateSpec>(json.ToJsonString())!;
        Assert.Empty(old.CodeownerOids);
        Assert.Empty(old.EngineeringManagerOids);
        Assert.Null(old.RequiredAuthContext);

        GateSpec high = Samples.Gate with { RequiresStepUp = true, RequiredAuthContext = "c1" };
        GateSpec back = JsonSerializer.Deserialize<GateSpec>(JsonSerializer.Serialize(high))!;
        Assert.Equal("c1", back.RequiredAuthContext);
        Assert.Equal(["oid-chen", "oid-larsen"], back.CodeownerOids);
        Assert.Equal(["oid-kim"], back.EngineeringManagerOids);
    }

    [Fact]
    public void Gate_view_and_decision_members_default_to_the_old_behaviour()
    {
        var view = new GateView(Samples.Gate.GateId, GateKind.PlanApproval, GateStatus.Open, "nonce-1", 1, Samples.Sha, Samples.Now, 0, []);
        Assert.False(view.RequiresStepUp);
        Assert.Null(view.RequiredAuthContext);
        Assert.False(view.OverlapAcknowledgementRequired || view.QuarantineAcknowledgementRequired);
        Assert.Null(view.Budget);
        Assert.Null(new GateDecision(Samples.Actor, DecisionKind.Approve, "A", null, Samples.Now).EffectiveRoles);
    }

    [Fact]
    public void Expiry_is_capped_at_seven_calendar_days()
    {
        Assert.Equal(TimeSpan.FromDays(5), Samples.Gate.EffectiveExpiry());
        Assert.Equal(TimeSpan.FromDays(7), (Samples.Gate with { Expiry = TimeSpan.FromDays(12) }).EffectiveExpiry());
        Assert.Equal(TimeSpan.FromDays(7), (Samples.Gate with { Expiry = TimeSpan.Zero }).EffectiveExpiry());
    }

    [Fact]
    public void Business_time_skips_nights_weekends_and_holidays()
    {
        BusinessCalendar calendar = BusinessCalendar.Standard() with { Holidays = [new DateOnly(2026, 11, 26)] };
        var fridayAfternoon = new DateTimeOffset(2026, 11, 6, 15, 0, 0, TimeSpan.Zero);
        Assert.Equal(new DateTimeOffset(2026, 11, 9, 11, 0, 0, TimeSpan.Zero), calendar.AddBusinessTime(fridayAfternoon, TimeSpan.FromHours(4)));
        Assert.Equal(new DateTimeOffset(2026, 11, 13, 15, 0, 0, TimeSpan.Zero), calendar.AddBusinessDays(fridayAfternoon, 5));
        var wednesday = new DateTimeOffset(2026, 11, 25, 16, 0, 0, TimeSpan.Zero);
        Assert.Equal(new DateTimeOffset(2026, 11, 27, 16, 0, 0, TimeSpan.Zero), calendar.AddBusinessDays(wednesday, 1));
        var eastern = BusinessCalendar.Standard(-300);
        Assert.Equal(new DateTimeOffset(2026, 11, 9, 14, 0, 0, TimeSpan.Zero), eastern.AddBusinessTime(new DateTimeOffset(2026, 11, 7, 12, 0, 0, TimeSpan.Zero), TimeSpan.FromHours(0)));
    }

    [Fact]
    public void Decisive_decision_ignores_answers()
    {
        var result = new GateResult(GateStatus.Decided, [GateDecision.Answer(Samples.Inbox, Samples.Now), new GateDecision(Samples.Actor, DecisionKind.TakeOver, null, null, Samples.Now)]);
        Assert.Equal(DecisionKind.TakeOver, result.Decisive()!.Decision);
        Assert.Null(new GateResult(GateStatus.Expired, []).Decisive());
        Assert.True(new BudgetRequestInfo(38m, 6m, 20m, 40m, 40m).NeedsEngineeringManager(81m));
    }
}
