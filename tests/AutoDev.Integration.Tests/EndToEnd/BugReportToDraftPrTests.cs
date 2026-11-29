using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using AutoDev.Activities.GitHubWriter.Api;
using AutoDev.Activities.Integrations.Chat;
using AutoDev.Activities.Integrations.GitHub;
using AutoDev.Activities.Integrations.Jira;
using AutoDev.Activities.LlmSteps.Claude;
using AutoDev.ApprovalSigner.Minting;
using AutoDev.Contracts;
using AutoDev.Contracts.Audit;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Phases;
using AutoDev.Contracts.Security;
using AutoDev.Contracts.Temporal;
using AutoDev.Data.Artifacts;
using AutoDev.Data.Ledger;
using AutoDev.Edge.Security.Identity;
using AutoDev.Edge.Security.Signer;
using AutoDev.Edge.Security.Verification;
using AutoDev.Integration.Tests.Support;
using AutoDev.Sandbox.Controller.Provisioning;
using AutoDev.Sandbox.Controller.Repos;
using AutoDev.Workflows.Cases;
using AutoDev.Workflows.Gates;
using Temporalio.Client;
using Temporalio.Exceptions;

namespace AutoDev.Integration.Tests.EndToEnd;

/// <summary>
/// A Slack bug report through the real Local stack (<see cref="LocalStack"/>): ingress, dispatcher, the spine, every activity
/// library with its Local fakes, the approval signer and an in-process <c>sandboxd</c> (spec Sections 2.3, 4.4, 8.5 and 12.2).
/// </summary>
public sealed class BugReportToDraftPrTests
{
    private const string Report = "@AutoDev timekeeping-api: billable hours on timesheets are floored to the quarter hour instead of rounded (7.7 h bills 7.5 h).";

    [Fact]
    public async Task A_slack_bug_report_becomes_a_draft_pr_after_an_approved_plan()
    {
        await using LocalStack stack = await LocalStack.StartAsync();
        string thread = await stack.PostSlackMessageAsync(Report);
        WorkflowHandle<CaseWorkflow> handle = await stack.CaseForThreadAsync(thread);

        // Stop 1: the plan waits for approval, after intake, investigation and planning ran on the real activities.
        CaseStatus awaiting = await LocalStack.WaitForAsync(handle, s => s.State == CaseStateName.AwaitingApproval && s.OpenGateId is not null, "the PlanApproval gate");
        Assert.Equal(GateKind.PlanApproval, awaiting.OpenGateKind);
        Assert.Equal((CaseKind.Bug, RiskTier.Medium, 1), (awaiting.Kind, awaiting.Tier, awaiting.PlanVersion));
        GateView gate = await GateAsync(stack, awaiting.OpenGateId!);
        Assert.Equal(GateStatus.Open, gate.Status);
        await AssertInvestigationAsync(stack, awaiting.CaseId);

        // The approver clicks Approve on the Slack card: ingress verifies the click, the signer mints the token, the dispatcher submits it.
        await ClickAsync(stack, gate, DecisionKind.Approve);

        // Stop 2: implemented in the sandbox, verified, published as a draft PR, waiting for review.
        CaseStatus review = await LocalStack.WaitForAsync(handle, s => s.State == CaseStateName.InReview, "InReview");
        Assert.NotNull(review.Pr);
        Assert.Equal(TimekeepingRepo.Repo, review.Pr.Repo);
        PullRequestInfo pr = await stack.GitHub.GetPullRequestAsync(TimekeepingRepo.Repo, review.Pr.Number, TestContext.Current.CancellationToken);
        Assert.True(pr.Draft);
        Assert.Equal("ssi-autodev", pr.HeadOwner);
        Assert.StartsWith($"autodev/{awaiting.CaseId}", pr.HeadRef, StringComparison.Ordinal);
        Assert.Equal(GateStatus.Approved, (await GateAsync(stack, gate.GateId)).Status);
        // The pushed commit is the Implementer's sandbox edit, extracted as impl.changeset and applied by the Writer.
        string published = Encoding.UTF8.GetString((await stack.GitHub.GetFileAsync(TimekeepingRepo.Repo, TimekeepingRepo.Service, pr.HeadSha, TestContext.Current.CancellationToken))!);
        Assert.Contains(TimekeepingRepo.FixedLine, published, StringComparison.Ordinal);
        Assert.DoesNotContain(TimekeepingRepo.BuggyLine, published, StringComparison.Ordinal);

        // The ledger holds every transition, in order.
        Assert.Equal(
            [
                CaseStateName.Triaging, CaseStateName.Investigating, CaseStateName.Planning, CaseStateName.AwaitingApproval,
                CaseStateName.AwaitingRepoLease, CaseStateName.Implementing, CaseStateName.Verifying, CaseStateName.Publishing, CaseStateName.InReview,
            ],
            await TransitionsUntilAsync(stack, awaiting.CaseId, CaseStateName.InReview));

        // No payload in any history of the case is over 256 KB.
        Assert.InRange(CaseHistories.Largest(await CaseHistories.CollectAsync(stack.Client, awaiting.CaseId, TimekeepingRepo.Repo)), 1, PayloadGuard.MaxBytes);

        AssertOnlyFakesWereCalled(stack);
    }

    [Fact]
    public async Task A_rejected_plan_closes_the_case_as_rejected()
    {
        await using LocalStack stack = await LocalStack.StartAsync();
        WorkflowHandle<CaseWorkflow> handle = await stack.CaseForThreadAsync(await stack.PostSlackMessageAsync(Report));
        CaseStatus awaiting = await LocalStack.WaitForAsync(handle, s => s.State == CaseStateName.AwaitingApproval && s.OpenGateId is not null, "the PlanApproval gate");
        GateView gate = await GateAsync(stack, awaiting.OpenGateId!);

        await ClickAsync(stack, gate, DecisionKind.Reject);

        // Spec Sections 4.4 and 12.2: Reject is terminal state Rejected; nothing is implemented or published.
        CaseOutcome outcome = await handle.GetResultAsync<CaseOutcome>();
        Assert.Equal(CaseStateName.Rejected, outcome.TerminalState);
        Assert.Equal(GateStatus.Rejected, (await GateAsync(stack, gate.GateId)).Status);
        Assert.Equal(CaseStateName.Rejected, (await TransitionsUntilAsync(stack, awaiting.CaseId, CaseStateName.Rejected))[^1]);
        Assert.Null(await stack.GitHub.FindOpenPullRequestAsync(TimekeepingRepo.Repo, "ssi-autodev", $"autodev/{awaiting.CaseId}/v1", TestContext.Current.CancellationToken));
        Assert.DoesNotContain(Model(stack).Calls, c => c.Options.ScriptKey == "implementer");
        // The closed case still feeds learning (spec Section 4.2): a detached run of retrospective-analyst.
        await stack.Client.GetWorkflowHandle(WorkflowIds.Learning(awaiting.CaseId)).GetResultAsync();
        Assert.Contains(Model(stack).Calls, c => c.Options.ScriptKey == "retrospective-analyst");
    }

    [Fact]
    public async Task A_decision_that_differs_from_the_tokens_dec_claim_is_refused()
    {
        await using LocalStack stack = await LocalStack.StartAsync();
        WorkflowHandle<CaseWorkflow> handle = await stack.CaseForThreadAsync(await stack.PostSlackMessageAsync(Report));
        CaseStatus awaiting = await LocalStack.WaitForAsync(handle, s => s.State == CaseStateName.AwaitingApproval && s.OpenGateId is not null, "the PlanApproval gate");
        GateView gate = await GateAsync(stack, awaiting.OpenGateId!);

        // The signer mints a portal token for Reject (dec = Reject); the request swaps the decision to Approve.
        string rejectToken = await MintPortalTokenAsync(stack, gate, DecisionKind.Reject);
        var forged = new GateDecisionRequest(gate.GateId, gate.PlanVersion, gate.PlanSha256, gate.Nonce, rejectToken, DecisionKind.Approve, "A", null, null,
            OverlapAcknowledged: true, QuarantineAcknowledged: true);
        WorkflowHandle<HumanGateWorkflow> gateHandle = stack.Client.GetWorkflowHandle<HumanGateWorkflow>(gate.GateId);
        await Assert.ThrowsAsync<WorkflowUpdateFailedException>(() => gateHandle.ExecuteUpdateAsync(wf => wf.SubmitDecisionAsync(forged),
            new WorkflowUpdateOptions(IdempotencyKeys.GateDecisionUpdateId(gate.GateId, LocalStack.ApproverOid, gate.Nonce))));

        // The validator refused it before it reached history: the gate is still open and the case still waits.
        Assert.Equal(GateStatus.Open, (await GateAsync(stack, gate.GateId)).Status);
        Assert.Equal(0, (await GateAsync(stack, gate.GateId)).DecisionCount);
        Assert.Equal(CaseStateName.AwaitingApproval, (await handle.QueryAsync(wf => wf.GetStatus())).State);
    }

    // ---- Helpers ----

    /// <summary>
    /// The investigation's cross-group contract (integration plan): the Investigator's harness hashes the cited lines read
    /// through sandboxd, ValidateEvidence accepts that <c>quoteSha256</c> at the pinned SHA, and ConfirmRepro reproduces the
    /// Reproducer's test with the fake toolchain (3 of 3 assertion failures).
    /// </summary>
    private static async Task AssertInvestigationAsync(LocalStack stack, string caseId)
    {
        InvestigationOutcome investigation = await stack.Client.GetWorkflowHandle(WorkflowIds.Phase(caseId, PhaseKind.Investigate, 1))
            .GetResultAsync<InvestigationOutcome>();
        Assert.Equal((InvestigationOutcomeKind.Diagnosed, ReproStatus.Reproduced), (investigation.Kind, investigation.Repro));
        IArtifactStore artifacts = stack.Workers.Services.GetRequiredService<IArtifactStore>();
        using JsonDocument report = JsonDocument.Parse(await artifacts.GetContentAsync(investigation.ReportRef!, TestContext.Current.CancellationToken));
        Assert.Matches("^[0-9a-f]{64}$", report.RootElement.GetProperty("suspects")[0].GetProperty("quoteSha256").GetString());
        using JsonDocument validation = JsonDocument.Parse(await artifacts.GetContentAsync(investigation.ValidationRef!, TestContext.Current.CancellationToken));
        Assert.Equal((1, 0), (validation.RootElement.GetProperty("validCount").GetInt32(), validation.RootElement.GetProperty("droppedCount").GetInt32()));
    }

    private static Task<GateView> GateAsync(LocalStack stack, string gateId) =>
        stack.Client.GetWorkflowHandle<HumanGateWorkflow>(gateId).QueryAsync(wf => wf.GetGate());

    /// <summary>
    /// A Slack <c>block_actions</c> click on the gate card the fake Slack channel received, signed with the test signing secret
    /// and posted to ingress; waits until the dispatcher's <c>SubmitDecision</c> is recorded on the gate.
    /// </summary>
    private static async Task ClickAsync(LocalStack stack, GateView gate, DecisionKind decision)
    {
        FakeChatPost card = stack.Slack.Posts.Last(p => p.Card.Actions.Any(a => a.Value.GateId == gate.GateId));
        CardAction button = card.Card.Actions.Single(a => a.Value.Decision == decision);
        string payload = JsonSerializer.Serialize(new
        {
            type = "block_actions",
            api_app_id = LocalStack.SlackAppId,
            team = new { id = Ingress.Dev.DevMessagesEndpoint.Workspace },
            user = new { id = LocalStack.ApproverSlackId, team_id = Ingress.Dev.DevMessagesEndpoint.Workspace },
            container = new { type = "message", message_ts = card.MessageId, channel_id = card.Channel },
            trigger_id = "1111.2222.trigger",
            actions = new[] { new { action_id = button.Id, value = button.Value.ToJson(), action_ts = $"{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}.000100" } },
        });
        byte[] body = Encoding.UTF8.GetBytes("payload=" + Uri.EscapeDataString(payload));
        string timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/slack/interactivity") { Content = new ByteArrayContent(body) };
        request.Content.Headers.ContentType = new("application/x-www-form-urlencoded");
        request.Headers.Add(SlackRequestSignature.TimestampHeader, timestamp);
        request.Headers.Add(SlackRequestSignature.SignatureHeader, SlackRequestSignature.Compute(Encoding.UTF8.GetBytes(LocalStack.SlackSigningSecret), timestamp, body));
        using HttpResponseMessage response = await stack.IngressHttp.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await LocalStack.WaitUntilAsync(async () => await GateAsync(stack, gate.GateId) is { } view && (view.DecisionCount > 0 || view.Status != GateStatus.Open),
            $"the {decision} decision on {gate.GateId}");
    }

    /// <summary>A portal token minted by the real approval signer from a development ID token with step-up.</summary>
    private static async Task<string> MintPortalTokenAsync(LocalStack stack, GateView gate, DecisionKind decision)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string idToken = LocalDevIdTokens.Create(stack.Keys.PortalDevKey, LocalStack.PortalClientId, LocalStack.ApproverOid, now, now.AddMinutes(-1),
            ["pwd", "mfa"], ["c1"], TimeSpan.FromMinutes(10));
        MintResponse mint = await stack.Signer.Services.GetRequiredService<ActorTokenMinter>()
            .MintForPortalAsync(new PortalMintRequest(idToken, ActorActions.GateDecide, gate.GateId, gate.Nonce, RequireStepUp: false, decision), TestContext.Current.CancellationToken);
        Assert.Null(mint.Rejection);
        Assert.Equal(decision, VerifiedActorToken.Read(mint.Token!).Decision);
        return mint.Token!;
    }

    /// <summary>
    /// The states the ledger recorded, once it holds <paramref name="last"/>: <c>RecordCaseTransition</c> is an activity the case
    /// runs after it changed state, so <c>GetStatus</c> can report a state before its ledger row exists.
    /// </summary>
    private static async Task<IReadOnlyList<CaseStateName>> TransitionsUntilAsync(LocalStack stack, string caseId, CaseStateName last)
    {
        ILedgerStore ledger = stack.Workers.Services.GetRequiredService<ILedgerStore>();
        IReadOnlyList<CaseStateName> states = [];
        await LocalStack.WaitUntilAsync(async () =>
            (states = Transitions(await ledger.ReadCaseAsync(LocalStack.Tenant, caseId, TestContext.Current.CancellationToken))).Contains(last),
            $"the {last} transition in the ledger");
        return states;
    }

    private static ScriptedLlmClient Model(LocalStack stack) => Assert.IsType<ScriptedLlmClient>(stack.Workers.Services.GetRequiredService<ILlmClient>());

    /// <summary>The states the ledger's <c>case.transition</c> entries entered, in order (event key <c>transition:{case}:{ms}:{state}</c>).</summary>
    private static IReadOnlyList<CaseStateName> Transitions(IReadOnlyList<LedgerEntry> ledger) =>
        [.. ledger.Where(e => e.Action == CaseTransitions.Action).Select(e => Enum.Parse<CaseStateName>(e.EventKey.Split(':')[^1]))];

    /// <summary>Every external system was a Local fake, and the fakes saw the run (spec Section 11.6).</summary>
    private static void AssertOnlyFakesWereCalled(LocalStack stack)
    {
        IServiceProvider services = stack.Workers.Services;
        Assert.All(services.GetServices<IChatChannel>(), channel => Assert.IsType<FakeChatChannel>(channel));
        Assert.IsType<FakeJiraClient>(services.GetRequiredService<IJiraClient>());
        Assert.IsType<FakeGitHub>(services.GetRequiredService<IGitHubWriteApi>());
        Assert.IsType<FakeGitHubReader>(services.GetRequiredService<IGitHubReader>());
        Assert.IsType<LocalRepoRemote>(services.GetRequiredService<IRepoRemote>());
        Assert.IsType<LocalSandboxProvisioner>(services.GetRequiredService<ISandboxProvisioner>());
        Assert.IsType<InMemoryActorDirectory>(stack.Signer.Services.GetRequiredService<IActorDirectory>());
        Assert.IsType<InMemoryActorDirectory>(stack.Dispatcher.Services.GetRequiredService<IActorDirectory>());

        ScriptedLlmClient model = Model(stack);
        Assert.Equal(
            ["content-safety-screen", "intake-triage", "investigator", "reproducer", "diagnosis-synthesizer", "solution-planner", "plan-critic",
             "implementer", "change-reviewer", "pr-narrator"],
            model.Calls.Select(c => c.Options.ScriptKey).Distinct());
        Assert.Contains(stack.Slack.Posts, p => p.Card.Actions.Count > 0);
    }
}
