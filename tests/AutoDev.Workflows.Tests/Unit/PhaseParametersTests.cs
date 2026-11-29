using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Phases;
using AutoDev.Workflows.Cases;
using AutoDev.Workflows.Phases;
using AutoDev.Workflows.Tests.Support;
using static AutoDev.Workflows.Tests.Support.States;

namespace AutoDev.Workflows.Tests.Unit;

/// <summary>What the case hands each phase as values (spec Sections 2.3, 4.7, 5.3 and 8.6).</summary>
public sealed class PhaseParametersTests
{
    [Fact]
    public void Intake_gets_the_inbox_refs_channel_and_synthetic_flag()
    {
        CaseState s = Received(synthetic: true);
        PhaseParameters intake = s.PhaseInput(PhaseKind.Intake).Params();
        Assert.Equal([s.Start.InboxRef], intake.InboxRefs);
        Assert.Equal(TestData.Channel, intake.Channel);
        Assert.True(intake.Synthetic);

        // Later phases keep the channel (Planning renders the card for its platform) but never re-read the messages.
        PhaseParameters plan = Planning().PhaseInput(PhaseKind.Plan).Params();
        Assert.Empty(plan.InboxRefs);
        Assert.Equal(TestData.Channel, plan.Channel);
        Assert.False(plan.Synthetic);
    }

    [Fact]
    public void The_fork_owner_comes_from_routing_and_only_Local_mode_falls_back()
    {
        RoutingDecision routing = TestData.Routing();
        Assert.Equal(TestData.ForkOwner, ForkOwners.For(routing, TestData.Repo, localFallback: false));
        Assert.Equal(TestData.ForkOwner, ForkOwners.For(routing, TestData.Repo, localFallback: true));
        Assert.Null(ForkOwners.For(routing with { ForkOwner = null }, TestData.Repo, localFallback: false));
        Assert.Null(ForkOwners.For(null, TestData.Repo, localFallback: false));
        Assert.Equal("ssi-autodev", ForkOwners.For(routing with { ForkOwner = "" }, TestData.Repo, localFallback: true));
        Assert.False(ForkOwners.LocalFallback);                                // nothing outside a Local host turns it on
    }

    [Fact]
    public void Steps_ask_for_the_pinned_version_the_LLM_step_registry_resolves() =>
        Assert.Equal("pinned", LlmStepVersions.Pinned);                       // ConfigBundle.PinnedVersion (G3) is the same literal

    [Fact]
    public void The_Implementer_sandbox_is_bound_to_the_approved_scope_plus_tests()
    {
        PhaseParameters p = new() { ApprovedScope = TestData.Scope, NewFiles = ["src/Timekeeping.Domain/Shifts/ShiftClock.cs", TestData.Scope[0]] };
        IReadOnlyList<string> scope = ImplementationWorkflow.WritableScope(p);
        Assert.Equal([.. TestData.Scope, "src/Timekeeping.Domain/Shifts/ShiftClock.cs", .. ImplementationWorkflow.TestGlobs], scope);
        Assert.Equal(scope.Count, scope.Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain("**", scope);                                   // never the whole repo
    }
}
