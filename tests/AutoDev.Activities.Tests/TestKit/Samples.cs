using AutoDev.Activities.Integrations.Chat;
using AutoDev.Contracts;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;

namespace AutoDev.Activities.Tests.TestKit;

/// <summary>Fictional sample data from the spec's simulator (Section 12.1). No real people or PHI.</summary>
internal static class Samples
{
    public const string PortalHost = "autodev.ssi.test";
    public static readonly Uri Portal = new($"https://{PortalHost}/");
    public static readonly ChannelRef SlackThread = new(ChatPlatform.Slack, "T0001", "C0TIMEKEEP", "1730646000.000100");
    public static readonly ChannelRef TeamsThread = new(ChatPlatform.Teams, "tenant-guid", "19:perdiem-qa@thread.tacv2", "1730646000100");

    public static CardComposer Composer() => new(new CardLinks(Portal));

    public static GateSpec PlanGate(ChannelRef channel, bool portalOnly = false) => new()
    {
        GateId = $"case/{TestStores.CaseId}/gate/1",
        CaseId = TestStores.CaseId,
        Tenant = TestStores.Tenant,
        Kind = GateKind.PlanApproval,
        PlanVersion = 1,
        PlanSha256 = "3f9a1c27b0d4e5f60718293a4b5c6d7e8f9012345678901234567890abcdef12",
        BaseSha = "7c1e9a4",
        Nonce = "n-0001",
        Tier = RiskTier.Medium,
        Quorum = 1,
        RequiredRoles = [ActorRole.PlanApprover],
        Eligible = new Dictionary<string, IReadOnlyList<ActorRole>> { ["oid-mchen"] = [ActorRole.PlanApprover, ActorRole.TechLead] },
        AllowedDecisions = [DecisionKind.Approve, DecisionKind.RequestChanges, DecisionKind.Reject],
        RequesterOid = "oid-dokafor",
        CaseOwnerOid = "oid-palvarez",
        PortalOnly = portalOnly,
        TrustedKeys = TrustedKeys.Empty,
        Calendar = BusinessCalendar.Standard(),
        Expiry = TimeSpan.FromDays(5),
        Channel = channel,
        ScopePaths = ["src/Timekeeping.Domain/Shifts/ShiftWindow.cs", "tests/Timekeeping.Domain.Tests/ShiftWindowTests.cs"],
    };

    // The plan text deliberately carries hostile model output: a mention, a link, a broadcast and markdown.
    public static ProposalSummary Proposal() => new(TestStores.CaseId, 1, PlanGate(SlackThread).PlanSha256, "A", "Medium", 3.90m,
        [
            new ProposalOption("A", "Roll the end to the next local day <!channel> see <https://evil.example|docs>", ["src/Timekeeping.Domain/Shifts/ShiftWindow.cs"], 45, 4, []),
            new ProposalOption("B", "Revert PR #1412 [click](https://evil.example) @here", ["src/Timekeeping.Domain/Shifts/ShiftWindow.cs"], 30, 1, []),
        ], [], 2);
}
