using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Tests.Constants;

/// <summary>Deterministic IDs, keys and paths exactly as spec Sections 4.2, 6.2, 7.1 and 10.4 write them.</summary>
public sealed class IdentifierTests
{
    private const string CaseId = "AD-2026-004211";

    [Fact]
    public void Workflow_ids_follow_the_catalog()
    {
        Assert.Equal("case/AD-2026-004211", WorkflowIds.Case(CaseId));
        Assert.Equal("case/AD-2026-004211/intake/a1", WorkflowIds.Phase(CaseId, PhaseKind.Intake, 1));
        Assert.Equal("case/AD-2026-004211/investigate/a2", WorkflowIds.Phase(CaseId, PhaseKind.Investigate, 2));
        Assert.Equal("case/AD-2026-004211/plan/v3", WorkflowIds.Phase(CaseId, PhaseKind.Plan, 3));
        Assert.Equal("case/AD-2026-004211/implement/a2.r1", WorkflowIds.Phase(CaseId, PhaseKind.Implement, 2, 1));
        Assert.Equal("case/AD-2026-004211/verify/a1", WorkflowIds.Phase(CaseId, PhaseKind.Verify, 1));
        Assert.Equal("case/AD-2026-004211/publish/a1", WorkflowIds.Phase(CaseId, PhaseKind.Publish, 1));
        Assert.Equal("case/AD-2026-004211/learn/a1", WorkflowIds.Learning(CaseId));
        Assert.Equal("case/AD-2026-004211/gate/4", WorkflowIds.Gate(CaseId, 4));
        Assert.Equal("repo/ssi/timekeeping-api", WorkflowIds.RepoCoordinator(new RepoId("ssi", "timekeeping-api")));
        Assert.Throws<ArgumentException>(() => WorkflowIds.Case("case-1"));
        Assert.Throws<ArgumentOutOfRangeException>(() => WorkflowIds.Phase(CaseId, PhaseKind.Plan, 0));
    }

    [Fact]
    public void Case_id_is_parsed_back_from_any_case_workflow_id()
    {
        Assert.True(WorkflowIds.TryParseCaseId("case/AD-2026-004211/implement/a2", out string? id));
        Assert.Equal(CaseId, id);
        Assert.True(WorkflowIds.TryParseCaseId("case/AD-2026-004211", out _));
        Assert.False(WorkflowIds.TryParseCaseId("repo/ssi/x", out _));
        Assert.False(WorkflowIds.TryParseCaseId("case/not-a-case", out _));
        Assert.Equal("AD-2026-000007", Identifiers.CaseId(2026, 7));
    }

    [Fact]
    public void Idempotency_keys_match_section_10_4()
    {
        Assert.Equal("slack:T1:Ev1", IdempotencyKeys.SlackEvent("T1", "Ev1"));
        Assert.Equal("slack-int:T1:1.2:approve:3.4:U1", IdempotencyKeys.SlackInteraction("T1", "1.2", "approve", "3.4", "U1"));
        Assert.Equal("teams:tid:act1", IdempotencyKeys.TeamsActivity("tid", "act1"));
        Assert.Equal("gh:d-1", IdempotencyKeys.GitHubDelivery("d-1"));
        Assert.Equal(TimeSpan.FromDays(45), IdempotencyKeys.RetentionFor("gh:d-1"));
        Assert.Equal(TimeSpan.FromHours(25), IdempotencyKeys.RetentionFor("slack:T1:Ev1"));
        Assert.Equal("case/AD-2026-004211/gate/2:oid-1:n1", IdempotencyKeys.GateDecisionUpdateId("case/AD-2026-004211/gate/2", "oid-1", "n1"));
        Assert.Equal("AD-2026-004211:implement:a2:change-reviewer:abc", IdempotencyKeys.LlmStep(CaseId, PhaseKind.Implement, 2, "change-reviewer", "abc"));
        Assert.Equal("autodev/AD-2026-004211/v1", IdempotencyKeys.Branch(CaseId, 1));
        Assert.Equal("ssi-autodev:autodev/AD-2026-004211/v1", IdempotencyKeys.ForkHead("ssi-autodev", IdempotencyKeys.Branch(CaseId, 1)));
        Assert.Equal("<!-- autodev:AD-2026-004211:ci-rerun:7001 -->", IdempotencyKeys.CiRerunMarker(CaseId, 7001));
        Assert.Equal("AD-2026-004211:1", IdempotencyKeys.LeaseId(CaseId, 1));

        var inputs = new[] { new ArtifactRef("art_1", new string('a', 64), "plan.options"), new ArtifactRef("art_2", new string('b', 64), "gate.decision") };
        Assert.Equal(IdempotencyKeys.InputSha256(inputs), IdempotencyKeys.InputSha256(inputs.ToList()));
        Assert.NotEqual(IdempotencyKeys.InputSha256(inputs), IdempotencyKeys.InputSha256(inputs.Reverse()));
    }

    [Fact]
    public void Ulids_are_26_crockford_characters_ordered_by_time()
    {
        var t = new DateTimeOffset(2026, 11, 3, 15, 0, 0, TimeSpan.Zero);
        string a = Identifiers.ArtifactId(t, Guid.Parse("11111111-1111-1111-1111-111111111111"));
        string b = Identifiers.ArtifactId(t.AddMilliseconds(1), Guid.Parse("00000000-0000-0000-0000-000000000000"));
        Assert.StartsWith("art_", a);
        Assert.Equal(30, a.Length);
        Assert.Matches("^art_[0-9A-HJKMNP-TV-Z]{26}$", a);
        Assert.True(string.CompareOrdinal(a, b) < 0);
        Assert.Equal(a, Identifiers.ArtifactId(t, Guid.Parse("11111111-1111-1111-1111-111111111111")));
        Assert.StartsWith("ar_", Identifiers.AgentRunId(t, Guid.Empty));
        Assert.Equal("AD-2026-004211/plan/v1/solution-planner", Identifiers.ConversationId(CaseId, PhaseKind.Plan, "v1", "solution-planner"));
        Assert.Equal(64, Identifiers.ActorIdHash(new byte[32], "oid").Length);
    }

    [Fact]
    public void Thread_keys_round_trip_for_slack_and_teams()
    {
        var slack = ChannelRef.Parse("slack:T024BE7LD/C07TKBUGS/1793715525.001200");
        Assert.Equal(new ChannelRef(ChatPlatform.Slack, "T024BE7LD", "C07TKBUGS", "1793715525.001200"), slack);
        Assert.Equal("slack:T024BE7LD/C07TKBUGS/1793715525.001200", slack.ThreadKey());
        var teams = ChannelRef.Parse("teams:tid/19:abc/def@thread.tacv2/1700000000");
        Assert.Equal("19:abc/def@thread.tacv2", teams.Channel);
        Assert.False(ChannelRef.TryParse("email:x/y/z", out _));
        Assert.False(ChannelRef.TryParse("slack:T1/C1", out _));
    }

    [Fact]
    public void Artifact_paths_follow_section_6_2()
    {
        var scope = ArtifactScope.ForPhase("ssi-core", CaseId, new DateTimeOffset(2026, 11, 3, 9, 0, 0, TimeSpan.Zero), PhaseKind.Implement, "a2");
        string sha = new('c', 64);
        Assert.Equal($"prod/cases/2026/11/{CaseId}/40-implement/a2/impl.changeset/{sha}.diff", ArtifactPaths.CleanBlob("prod", scope, ArtifactTypes.ImplChangeset, sha));
        Assert.Equal($"prod/cases/2026/11/{CaseId}/40-implement/a2/manifest.json", ArtifactPaths.AttemptManifest("prod", scope));
        Assert.Equal($"prod/cases/2026/11/{CaseId}/transcripts/art_X.jsonl", ArtifactPaths.RestrictedBlob("prod", scope, ArtifactTypes.AgentTranscript, "art_X"));
        Assert.Equal("2026/11/03/15.anchor.json", ArtifactPaths.LedgerAnchor(new DateTimeOffset(2026, 11, 3, 15, 0, 0, TimeSpan.Zero)));
        Assert.Equal("autodev-artifacts-ssi-core", ArtifactPaths.LogicalRoot("ssi-core"));
        Assert.Throws<ArgumentException>(() => ArtifactPaths.CleanBlob("prod", scope, ArtifactTypes.ChatRawEvent, sha));
        Assert.Throws<ArgumentException>(() => ArtifactPaths.CleanBlob("prod", scope with { Phase = "99-nope" }, ArtifactTypes.ImplChangeset, sha));
        Assert.Equal("30-gate", ArtifactScope.ForGate("ssi-core", CaseId, scope.CaseOpenedAt, 2).Phase);
        Assert.Equal(ArtifactContainer.Restricted, ArtifactTypes.Info(ArtifactTypes.ErrorDetail).Container);
        Assert.True(ArtifactTypes.Info(ArtifactTypes.GateDecision).Worm);
    }

    [Fact]
    public void Case_states_classify_as_section_4_3_says()
    {
        Assert.Equal(16, Enum.GetValues<CaseStateName>().Count(s => s.IsActive()));
        Assert.Equal(11, Enum.GetValues<CaseStateName>().Count(s => s.IsTerminal()));
        Assert.Equal(2, Enum.GetValues<CaseStateName>().Count(s => s.IsOverlay()));
        Assert.True(CaseStateName.AwaitingRepoLease.UsesLease());
        Assert.False(CaseStateName.InReview.UsesLease());
        Assert.True(CaseStateName.Parked.ReleasesOnEntry());
        Assert.Equal(GateKind.BudgetExtension, CaseStateName.AwaitingBudgetApproval.GateKind());
        Assert.All(Enum.GetValues<GateKind>(), k => Assert.Equal(k, k.WaitingState().GateKind()));
        Assert.Equal(ParkReason.SpendLimit, ParkReasons.FromErrorType(ErrorTypes.SpendLimit));
        Assert.Equal(ParkReason.InfrastructureFault, ParkReasons.FromErrorType("Whatever"));
        Assert.Equal(TimeSpan.FromMinutes(105), PhaseKind.Investigate.HardTimeout());
        Assert.Equal(WorkflowTypes.Implementation, PhaseKind.Implement.WorkflowType());
    }
}
