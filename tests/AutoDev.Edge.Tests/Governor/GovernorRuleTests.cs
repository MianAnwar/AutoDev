using System.Text;
using System.Text.Json;
using AutoDev.Contracts;
using AutoDev.Governor;
using AutoDev.Governor.GitHub;
using AutoDev.Governor.Rules;
using AutoDev.Governor.Service;
using Microsoft.Extensions.Time.Testing;

namespace AutoDev.Edge.Tests.Governor;

/// <summary>The <c>autodev/governance</c> rules for AutoDev's own changes (spec Section 8.10) and the governed-PR split (8.4).</summary>
public sealed class GovernorRuleTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 24, 9, 0, 0, TimeSpan.Zero);
    private const string Head = "1111111111111111111111111111111111111111";
    private const string OldHead = "0000000000000000000000000000000000000000";

    private static readonly GovernorOptions Options = new()
    {
        ConfigRepos = ["ssi/autodev-config", "ssi/autodev-policy"],
        AiPlatformTeam = "ssi/ai-platform",
        SecurityTeam = "ssi/security",
        RaiBoardTeam = "ssi/rai-board",
        EvidenceChecks = ["autodev/eval-gate"],
        ModelChangePaths = ["agents/*/model.yaml"],
        ToolPolicyPaths = ["agents/*/tools.yaml"],
    };

    private static readonly TeamRoster Roster = new(new Dictionary<string, IReadOnlySet<string>>
    {
        ["ssi/ai-platform"] = new HashSet<string>(["ana", "both"], StringComparer.OrdinalIgnoreCase),
        ["ssi/security"] = new HashSet<string>(["sam", "both"], StringComparer.OrdinalIgnoreCase),
        ["ssi/rai-board"] = new HashSet<string>(["rita"], StringComparer.OrdinalIgnoreCase),
    });

    private static ReviewFact Approve(string login, string commit = Head, int minute = 1) => new(login, "APPROVED", commit, T0.AddMinutes(minute));

    private static PullRequestSnapshot Pr(IEnumerable<ChangedFile>? files = null, IEnumerable<ReviewFact>? reviews = null,
        IEnumerable<CheckFact>? checks = null, string author = "dev", string headRef = "prompt-tweak", IEnumerable<CommitFact>? commits = null) =>
        new("ssi/autodev-config", 5, Head, headRef, author,
            (files ?? [new ChangedFile("agents/implementer/prompt.md", "modified")]).ToList(),
            (reviews ?? [Approve("ana"), Approve("sam")]).ToList(),
            (commits ?? [new CommitFact(Head, author, false)]).ToList(),
            (checks ?? [new CheckFact("autodev/eval-gate", "success")]).ToList());

    private static GovernanceVerdict Evaluate(PullRequestSnapshot pr) => ConfigChangeRules.Evaluate(pr, Roster, Options);

    private static void AssertFails(GovernanceVerdict verdict, string ruleId)
    {
        Assert.Equal(GovernanceConclusion.Failure, verdict.Conclusion);
        Assert.Contains(verdict.Rules, r => r.Id == ruleId && !r.Passed);
        Assert.Contains($"FAIL `{ruleId}`", verdict.Summary(), StringComparison.Ordinal);
    }

    [Fact]
    public void Passes_with_both_codeowner_teams_and_eval_evidence()
    {
        GovernanceVerdict verdict = Evaluate(Pr());
        Assert.Equal(GovernanceConclusion.Success, verdict.Conclusion);
        Assert.All(verdict.Rules, r => Assert.True(r.Passed, r.Id));
    }

    [Fact]
    public void Fails_without_a_security_approval() => AssertFails(Evaluate(Pr(reviews: [Approve("ana")])), "approval.security");

    [Fact]
    public void A_stale_approval_on_an_older_head_does_not_count() =>
        AssertFails(Evaluate(Pr(reviews: [Approve("ana"), Approve("sam", OldHead)])), "approval.security");

    [Fact]
    public void The_author_cannot_approve_their_own_change() =>
        AssertFails(Evaluate(Pr(author: "sam", reviews: [Approve("ana"), Approve("sam")])), "approval.security");

    [Fact]
    public void One_person_in_both_teams_cannot_satisfy_both_approvals() =>
        AssertFails(Evaluate(Pr(reviews: [Approve("both")])), "approval.security");

    [Fact]
    public void An_outstanding_change_request_blocks_until_the_reviewer_approves()
    {
        ReviewFact request = new("sam", "CHANGES_REQUESTED", Head, T0.AddMinutes(2));
        AssertFails(Evaluate(Pr(reviews: [Approve("ana"), Approve("both"), request])), "no_changes_requested");
        Assert.Equal(GovernanceConclusion.Success, Evaluate(Pr(reviews: [Approve("ana"), request, Approve("sam", minute: 3)])).Conclusion);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("failure")]
    public void Fails_without_successful_eval_gate_evidence(string? conclusion) =>
        AssertFails(Evaluate(Pr(checks: conclusion is null ? [] : [new CheckFact("autodev/eval-gate", conclusion)])), "eval_gate");

    [Fact]
    public void A_model_change_needs_a_model_change_record()
    {
        ChangedFile model = new("agents/implementer/model.yaml", "modified");
        AssertFails(Evaluate(Pr(files: [model])), "model_change_record");
        Assert.Equal(GovernanceConclusion.Success,
            Evaluate(Pr(files: [model, new ChangedFile("change-records/mcr/2026-11-implementer.md", "added")])).Conclusion);
    }

    [Fact]
    public void A_tool_allowlist_change_or_new_agent_needs_the_rai_board()
    {
        AssertFails(Evaluate(Pr(files: [new ChangedFile("agents/implementer/tools.yaml", "modified")])), "rai_board");
        AssertFails(Evaluate(Pr(files: [new ChangedFile("agents/triager/agent.yaml", "added")])), "rai_board");
        Assert.Equal(GovernanceConclusion.Success, Evaluate(Pr(files: [new ChangedFile("agents/implementer/tools.yaml", "modified")],
            reviews: [Approve("ana"), Approve("sam"), Approve("rita")])).Conclusion);
    }

    [Theory]
    [InlineData("autodev/AD-2026-000007/v1", null, false, true)]
    [InlineData("fix/typo", "autodev-writer[bot]", false, true)]
    [InlineData("fix/typo", "dev", true, true)]
    [InlineData("fix/typo", "dev", false, false)]
    public void Classifies_governed_pull_requests(string headRef, string? author, bool trailer, bool governed) =>
        Assert.Equal(governed, GovernedPrClassifier.IsGoverned(Pr(headRef: headRef, commits: [new CommitFact(Head, author, trailer)]), "autodev-writer[bot]"));

    [Fact]
    public void Reads_the_autodev_case_trailer_only_on_its_own_line()
    {
        Assert.True(GovernedPrClassifier.HasAutoDevTrailer("Fix rounding\n\nAutoDev-Case: AD-2026-004211\r\nAutoDev-Plan: v1"));
        Assert.False(GovernedPrClassifier.HasAutoDevTrailer("Mentions AutoDev-Case: in prose"));
    }

    [Fact]
    public async Task Evaluator_posts_not_applicable_for_ordinary_prs_and_fails_closed_for_governed_ones()
    {
        var github = new InMemoryGovernorGitHub();
        github.SetPullRequest(Pr() with { Repo = "ssi/timekeeping-api", Number = 1, HeadRef = "feature/x" });
        github.SetPullRequest(Pr() with { Repo = "ssi/timekeeping-api", Number = 2, HeadRef = "autodev/AD-2026-000007/v1" });
        var evaluator = new GovernorEvaluator(github, Options, new FakeTimeProvider(T0));
        RepoId repo = RepoId.Parse("ssi/timekeeping-api");

        Assert.Equal(GovernanceConclusion.Success, (await evaluator.EvaluateAsync(repo, 1, TestContext.Current.CancellationToken)).Conclusion);
        Assert.Equal(GovernanceConclusion.Failure, (await evaluator.EvaluateAsync(repo, 2, TestContext.Current.CancellationToken)).Conclusion);
        Assert.Equal(2, github.Checks.Count);
        Assert.All(github.Checks, c => Assert.Equal(Head, c.HeadSha));
    }

    [Fact]
    public async Task Evaluator_applies_the_config_rules_with_live_team_rosters()
    {
        var github = new InMemoryGovernorGitHub();
        github.SetPullRequest(Pr());
        github.SetTeam("ssi/ai-platform", "ana");
        github.SetTeam("ssi/security", "sam");
        github.SetTeam("ssi/rai-board", "rita");
        var evaluator = new GovernorEvaluator(github, Options, new FakeTimeProvider(T0));

        GovernanceVerdict verdict = await evaluator.EvaluateAsync(RepoId.Parse("ssi/autodev-config"), 5, TestContext.Current.CancellationToken);
        Assert.Equal(GovernanceConclusion.Success, verdict.Conclusion);
    }

    [Fact]
    public void The_webhook_ignores_completion_of_the_governors_own_check()
    {
        byte[] Body(string name) => JsonSerializer.SerializeToUtf8Bytes(new
        {
            action = "completed",
            repository = new { full_name = "ssi/autodev-config" },
            check_run = new { name, pull_requests = new[] { new { number = 5 } } },
        });

        Assert.Empty(GovernorWebhook.AffectedPullRequests("check_run", Body(GovernorOptions.CheckName)));
        Assert.Single(GovernorWebhook.AffectedPullRequests("check_run", Body("autodev/eval-gate")));
        Assert.Single(GovernorWebhook.AffectedPullRequests("pull_request",
            Encoding.UTF8.GetBytes("""{"action":"synchronize","repository":{"full_name":"o/r"},"pull_request":{"number":3}}""")));
    }

    [Theory]
    [InlineData("agents/*/model.yaml", "agents/implementer/model.yaml", true)]
    [InlineData("agents/*/model.yaml", "agents/a/b/model.yaml", false)]
    [InlineData("**/tools.yaml", "agents/x/tools.yaml", true)]
    [InlineData("**/tools.yaml", "tools.yaml", true)]
    [InlineData("policies/**", "policies/risk/map.yaml", true)]
    public void Matches_path_globs(string pattern, string path, bool expected) => Assert.Equal(expected, PathGlob.IsMatch(pattern, path));
}
