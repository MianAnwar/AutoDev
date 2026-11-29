using AutoDev.Contracts;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Coordination;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Phases;
using AutoDev.Contracts.Security;
using AutoDev.Contracts.Temporal;
using AutoDev.Workflows.Cases;
using AutoDev.Workflows.Ops;
using AutoDev.Workflows.Tests.Support;
using static AutoDev.Workflows.Tests.Support.States;

namespace AutoDev.Workflows.Tests.Unit;

/// <summary>
/// Spec Section 4.2: payloads are records of refs and tests fail any payload over 256 KB. Every workflow input and output
/// is built at a deliberately large but reachable size (a long case, a busy repo, a crowded gate) and measured.
/// </summary>
public sealed class PayloadSizeTests
{
    private static IReadOnlyList<ArtifactRef> Refs(int count) =>
        [.. Enumerable.Range(0, count).Select(i => TestData.Ref($"type.{i % 45}", $"artifact-{i:D4}"))];

    private static CaseState LongCase()
    {
        CaseState s = InReview();
        var artifacts = Refs(60).ToDictionary(a => $"{a.Type}.{a.Id}", a => a);
        TrustedKeys keys = new([.. Enumerable.Range(0, 8).Select(i =>
            new TrustedKey($"key-{i}", KeyPurpose.ActorToken, new string('K', 124), T0, T0.AddYears(1)))]);
        return s with
        {
            Data = s.Data with
            {
                LatestArtifacts = artifacts,
                SeenInboxIds = [.. Enumerable.Range(0, CaseLimits.SeenInboxIdsKept).Select(i => $"slack:T024BE7LD:Ev{i:D10}")],
                PendingMessages = [.. Enumerable.Range(0, 20).Select(i => TestData.Message(s.Start, TestData.Inbox($"Ev{i}", T0), InboundMessageKind.ThreadReply, T0))],
                IntakeMessages = [.. Enumerable.Range(0, 4).Select(i => TestData.Inbox($"Q{i}", T0))],
                TrustedKeys = keys,
                ScopePaths = [.. Enumerable.Range(0, 200).Select(i => $"src/Timekeeping.Domain/Module{i}/File{i}.cs")],
                Feedback = Refs(10),
                EligibleOids = [.. Enumerable.Range(0, 60).Select(i => $"oid-{i:D8}-0000-0000-0000-000000000000")],
            },
        };
    }

    private static GateSpec CrowdedGate() => new()
    {
        GateId = $"case/{CaseId}/gate/12",
        CaseId = CaseId,
        Tenant = TestData.Tenant,
        Kind = GateKind.PlanApproval,
        Nonce = new string('n', 32),
        RequesterOid = TestData.Requester,
        CaseOwnerOid = TestData.Owner,
        TrustedKeys = new([.. Enumerable.Range(0, 8).Select(i => new TrustedKey($"key-{i}", KeyPurpose.ActorToken, new string('K', 124), T0, T0.AddYears(1)))]),
        Calendar = BusinessCalendar.Standard() with { Holidays = [.. Enumerable.Range(0, 30).Select(i => DateOnly.FromDateTime(T0.UtcDateTime).AddDays(i * 12))] },
        Channel = TestData.Channel,
        Eligible = Enumerable.Range(0, 300).ToDictionary(i => $"oid-{i:D8}-0000-0000-0000-000000000000",
            _ => (IReadOnlyList<ActorRole>)[ActorRole.PlanApprover, ActorRole.TechLead]),
        RoleSlots = [new RoleSlot([ActorRole.TechLead, ActorRole.EngineeringManager]), new RoleSlot([ActorRole.ProductOwner])],
        Ladder = [.. Enumerable.Range(0, 6).Select(i => new ReminderRung(TimeSpan.FromHours(4), i == 5))],
        ScopePaths = [.. Enumerable.Range(0, 200).Select(i => $"src/Timekeeping.Domain/Module{i}/File{i}.cs")],
    };

    [Fact]
    public void Every_workflow_input_and_output_stays_under_256_KB()
    {
        CaseState longCase = LongCase();
        GateSpec gate = CrowdedGate();
        string token = new('t', 1400);                                       // an ES256 actor token is about 1 KB
        GateResult result = new(GateStatus.Approved,
            [.. Enumerable.Range(0, 12).Select(i => Decision(DecisionKind.Approve, $"oid-{i}") with { ActorToken = token })],
            [.. Enumerable.Range(0, 60).Select(i => new CardCopy(ChatPlatform.Teams, $"19:channel-{i}@thread.tacv2", $"activity-{i:D20}", $"oid-{i}"))]);
        RepoCoordinatorState busyRepo = new(TestData.Repo,
            [.. Enumerable.Range(0, RepoCoordinatorState.MaxConcurrentLeases).Select(i => new LeaseRecord($"AD-2026-{i:D6}:1", $"case/AD-2026-{i:D6}", TestData.Scope, "token", T0, T0.AddHours(6)))],
            [.. Enumerable.Range(0, 300).Select(i => new LeaseAcquire($"case/AD-2026-{i:D6}", $"AD-2026-{i:D6}:1", [.. Enumerable.Range(0, 10).Select(p => $"src/Module{i}/File{p}.cs")], T0))],
            [.. Enumerable.Range(0, 300).Select(i => new SoftClaim($"case/AD-2026-{i:D6}", [.. Enumerable.Range(0, 10).Select(p => $"src/Module{i}/File{p}.cs")], new PrRef(TestData.Repo, i), T0))]);

        var payloads = new List<(string Name, object Value)>
        {
            ("CaseStart+snapshot", longCase.Start with { Snapshot = longCase.ToSnapshot() }),
            ("CaseOutcome", longCase.Outcome),
            ("CaseStatus", longCase.ToStatus()),
            ("GateSpec", gate),
            ("GateResult", result),
            ("GateView", new GateView(gate.GateId, gate.Kind, GateStatus.Open, gate.Nonce, 1, "sha", T0, 12, result.Cards!)),
            ("RepoCoordinatorState", busyRepo),
            ("IntakeOutcome", IntakeOutcome.Incomplete(Refs(150))),
            ("InvestigationOutcome", new InvestigationOutcome { Kind = InvestigationOutcomeKind.Incomplete, Mode = InvestigationMode.Bug, PartialRefs = Refs(150) }),
            ("PlanningOutcome", Proposal() with { PartialRefs = Refs(150), ScopePaths = longCase.Data.ScopePaths }),
            ("ImplOutcome", new ImplOutcome { Kind = ImplOutcomeKind.Incomplete, PartialRefs = Refs(150), RequestedScopePaths = longCase.Data.ScopePaths }),
            ("VerifyOutcome", new VerifyOutcome { Kind = VerifyOutcomeKind.ScopeViolation, PartialRefs = Refs(150), OutOfScopePaths = longCase.Data.ScopePaths }),
            ("PrPublication", Published() with { PartialRefs = Refs(150) }),
            ("LearningOutcome", new LearningOutcome { Kind = LearningOutcomeKind.Done, EvalCandidateRefs = Refs(20) }),
            ("OpsInput", new OpsInput(TestData.Tenant)),
        };
        foreach (PhaseKind phase in Enum.GetValues<PhaseKind>())
            payloads.Add(($"PhaseInput {phase}", longCase.PhaseInput(phase) with { Inputs = Refs(80) }));   // Intake carries the 4 inbox refs

        foreach ((string name, object value) in payloads)
        {
            int size = PayloadGuard.SizeOf(value);
            Assert.True(size <= PayloadGuard.MaxBytes, $"{name} is {size} bytes");
        }
    }

    [Fact]
    public void The_guard_rejects_an_oversized_payload() =>
        Assert.Throws<PayloadTooLargeException>(() => PayloadGuard.EnsureWithinLimit(IntakeOutcome.Incomplete(Refs(3000))));
}
