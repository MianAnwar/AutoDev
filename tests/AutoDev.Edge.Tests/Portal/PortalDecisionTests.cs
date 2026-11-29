using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using AutoDev.ApprovalSigner.Minting;
using AutoDev.Contracts;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using AutoDev.Data.Cases;
using AutoDev.Data.Inbox;
using AutoDev.Data.KillSwitches;
using AutoDev.Data.Ledger;
using AutoDev.Edge.Security.Identity;
using AutoDev.Edge.Security.Inbox;
using AutoDev.Edge.Security.Signer;
using AutoDev.Edge.Security.Verification;
using AutoDev.Edge.Tests.Dispatcher;
using AutoDev.Edge.Tests.TestSupport;
using AutoDev.Portal;
using AutoDev.Portal.Actions;
using AutoDev.Portal.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace AutoDev.Edge.Tests.Portal;

/// <summary>
/// Portal gate decisions are driven by the gate (<see cref="GateView"/>), not the case tier (review findings SEC-2, SEC-7 and
/// FUNC-1): step-up to the gate's authentication context and a written reason, the plan option minted as <c>opt</c>, the
/// acknowledgements the gate asks for, and the new cap of a budget extension. The signer is the real minter, in process.
/// </summary>
public sealed class PortalDecisionTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
    private const string CaseId = "AD-2026-000042";
    private const string ApproverOid = "0b1c2d3e-0000-4000-8000-0000000000c3";
    private const string Digest = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    private readonly FakeTimeProvider _time = new(Now);
    private readonly byte[] _devKey = RandomNumberGenerator.GetBytes(32);
    private readonly EcdsaTokenSigner _actorKey = EcdsaTokenSigner.Generate("signer-test", KeyPurpose.ActorToken);
    private readonly EcdsaTokenSigner _killSwitchKey = EcdsaTokenSigner.Generate("kill-switch-test", KeyPurpose.KillSwitch);
    private readonly TestBotFramework _bot = new();
    private readonly FakeEdgeWorkflowClient _temporal = new();
    private readonly PortalIdentityOptions _oidc;
    private readonly InProcessSigner _signer;
    private readonly PortalCommands _commands;

    private static string GateId => WorkflowIds.Gate(CaseId, 1);

    public PortalDecisionTests()
    {
        _oidc = new PortalIdentityOptions { ClientId = "autodev-portal-test", LocalDevSigningKey = Convert.ToBase64String(_devKey) };
        var directory = new InMemoryActorDirectory(new DirectoryOptions { LocalRoles = { [ApproverOid] = [nameof(ActorRole.PlanApprover)] } });
        var signerOptions = new SignerOptions { Tenant = "ssi-core" };
        var ledger = new InMemoryLedgerStore();
        var minter = new ActorTokenMinter(_actorKey,
            new ChatClickVerifier(TestSlack.Options(), TestBotFramework.Options(), new BotFrameworkTokenValidator(_bot.Metadata, TestBotFramework.Options(), _time), _time),
            new PortalTokenValidator(new LocalDevPortalTokenKeys(_devKey), _oidc, _time),
            directory, ledger, new RejectionTracker(signerOptions), signerOptions, _oidc, _time, NullLogger<ActorTokenMinter>.Instance);
        _signer = new InProcessSigner(minter);
        var inbox = new InboxWriter(new InMemoryInboxStore(), Substitute.For<IRawPayloadStore>(), _time);
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection([KeyValuePair.Create("AutoDev:Mode", (string?)"Local")]).Build();
        _commands = new PortalCommands(_temporal, _signer, inbox, new InMemoryCaseReadModel(), new InMemoryKillSwitchStore(), ledger,
            new InMemoryResumeAssertionStore(), Substitute.For<ITrustedKeySource>(), _killSwitchKey, Options.Create(new PortalOptions { Tenant = "ssi-core" }),
            _oidc, config, _time);
    }

    private GateDecisionRequest Submitted => Assert.Single(_temporal.Decisions).Request;

    [Fact]
    public async Task A_gate_that_requires_step_up_needs_it_below_high_tier()
    {
        Open(Gate(GateKind.ScopeChange) with { RequiresStepUp = true }, RiskTier.Medium);

        DecisionOutcome outcome = await DecideAsync(User(stepUpContexts: []), Form(DecisionKind.Reject, reason: "Out of scope"));

        Assert.Equal(PortalCommands.StepUpRequired, outcome.Code);
        Assert.Equal(_oidc.StepUpAuthContext, outcome.StepUpAuthContext);
        Assert.Empty(_temporal.Decisions);
    }

    [Fact]
    public async Task The_step_up_must_satisfy_the_gates_required_context_and_carry_a_written_reason()
    {
        Open(Gate(GateKind.ScopeChange) with { RequiresStepUp = true, RequiredAuthContext = "c2" }, RiskTier.Medium);

        DecisionOutcome wrongContext = await DecideAsync(User(stepUpContexts: ["c1"]), Form(DecisionKind.Reject, reason: "Out of scope"));
        Assert.Equal(PortalCommands.StepUpRequired, wrongContext.Code);
        Assert.Equal("c2", wrongContext.StepUpAuthContext);

        Assert.Equal("reason_required", (await DecideAsync(User(stepUpContexts: ["c2"]), Form(DecisionKind.Reject))).Code);
        Assert.Empty(_temporal.Decisions);

        Assert.Equal("submitted", (await DecideAsync(User(stepUpContexts: ["c2"]), Form(DecisionKind.Reject, reason: "Out of scope"))).Code);
        PortalMintRequest mint = _signer.PortalRequests[^1];
        Assert.True(mint.RequireStepUp);
        Assert.Equal("c2", mint.RequiredAuthContext);
        Assert.True(VerifiedActorToken.Read(Submitted.ActorToken).HasStepUpWithin(TimeSpan.FromMinutes(10), Now, "c2"));
        Assert.NotNull(Submitted.CommentRef);
    }

    [Fact]
    public async Task A_gate_without_step_up_needs_neither_step_up_nor_a_reason()
    {
        Open(Gate(GateKind.ScopeChange), RiskTier.Medium);

        Assert.Equal("submitted", (await DecideAsync(User(stepUpContexts: []), Form(DecisionKind.Reject))).Code);
        Assert.False(_signer.PortalRequests[^1].RequireStepUp);
        Assert.Null(_signer.PortalRequests[^1].RequiredAuthContext);
    }

    [Fact]
    public async Task A_high_tier_case_still_requires_step_up_when_the_gate_view_does_not_say_so()
    {
        Open(Gate(GateKind.PlanApproval), RiskTier.High);

        Assert.Equal(PortalCommands.StepUpRequired, (await DecideAsync(User(stepUpContexts: []), Form(DecisionKind.Reject, reason: "No"))).Code);
    }

    [Fact]
    public async Task A_blank_required_context_fails_closed()
    {
        Open(Gate(GateKind.ScopeChange) with { RequiresStepUp = true, RequiredAuthContext = " " }, RiskTier.Medium);

        Assert.Equal("bad_auth_context", (await DecideAsync(User(stepUpContexts: ["c1"]), Form(DecisionKind.Reject, reason: "No"))).Code);
        Assert.Empty(_temporal.Decisions);
    }

    [Fact]
    public async Task A_plan_approval_binds_the_chosen_option_into_the_request_and_the_token()
    {
        Open(Gate(GateKind.PlanApproval), RiskTier.Medium);

        Assert.Equal("submitted", (await DecideAsync(User(stepUpContexts: []), Form(DecisionKind.Approve, option: "B"))).Code);

        Assert.Equal("B", Submitted.Option);
        Assert.Equal("B", _signer.PortalRequests[^1].Option);
        Assert.True(VerifiedActorToken.TryVerifyDecision(Submitted.ActorToken, Keys, Now, GateId, Submitted.Nonce, DecisionKind.Approve, "B",
            GateKind.PlanApproval, out _, out _));
    }

    [Theory]
    [InlineData(null, "option_required")]
    [InlineData(" ", "option_required")]
    [InlineData("D", "malformed")]
    public async Task A_plan_approval_without_a_valid_option_is_refused_before_minting(string? option, string code)
    {
        Open(Gate(GateKind.PlanApproval), RiskTier.Medium);

        Assert.Equal(code, (await DecideAsync(User(stepUpContexts: []), Form(DecisionKind.Approve, option: option))).Code);
        Assert.Empty(_signer.PortalRequests);
        Assert.Empty(_temporal.Decisions);
    }

    [Fact]
    public async Task The_acknowledgements_the_gate_asks_for_are_required_and_passed_through()
    {
        Open(Gate(GateKind.PlanApproval) with { OverlapAcknowledgementRequired = true, QuarantineAcknowledgementRequired = true }, RiskTier.Medium);
        ClaimsPrincipal user = User(stepUpContexts: []);

        Assert.Equal("overlap_not_acknowledged", (await DecideAsync(user, Form(DecisionKind.Approve, option: "A", quarantineAck: true))).Code);
        Assert.Equal("quarantine_not_acknowledged", (await DecideAsync(user, Form(DecisionKind.Approve, option: "A", overlapAck: true))).Code);
        Assert.Empty(_temporal.Decisions);

        Assert.Equal("submitted", (await DecideAsync(user, Form(DecisionKind.Approve, option: "A", overlapAck: true, quarantineAck: true))).Code);
        Assert.True(Submitted.OverlapAcknowledged);
        Assert.True(Submitted.QuarantineAcknowledged);
    }

    [Fact]
    public async Task Acknowledgements_and_a_cap_are_never_assumed()
    {
        Open(Gate(GateKind.PlanApproval), RiskTier.Medium);

        Assert.Equal("submitted", (await DecideAsync(User(stepUpContexts: []), Form(DecisionKind.Approve, option: "A"))).Code);
        Assert.False(Submitted.OverlapAcknowledged);
        Assert.False(Submitted.QuarantineAcknowledged);
        Assert.Null(Submitted.NewCapUsd);
    }

    [Fact]
    public async Task A_budget_extension_approval_carries_a_new_cap_above_the_current_one()
    {
        Open(Gate(GateKind.BudgetExtension) with { Budget = new BudgetRequestInfo(18.40m, 4.10m, 10m, 20m, 20m) }, RiskTier.Medium);
        ClaimsPrincipal user = User(stepUpContexts: []);

        Assert.Equal("bad_cap", (await DecideAsync(user, Form(DecisionKind.Approve))).Code);
        Assert.Equal("bad_cap", (await DecideAsync(user, Form(DecisionKind.Approve, newCap: 20m))).Code);
        Assert.Empty(_temporal.Decisions);

        Assert.Equal("submitted", (await DecideAsync(user, Form(DecisionKind.Approve, newCap: 30m))).Code);
        Assert.Equal(30m, Submitted.NewCapUsd);
    }

    [Fact]
    public async Task A_budget_extension_without_budget_details_cannot_be_approved_here()
    {
        Open(Gate(GateKind.BudgetExtension), RiskTier.Medium);

        Assert.Equal("budget_unavailable", (await DecideAsync(User(stepUpContexts: []), Form(DecisionKind.Approve, newCap: 30m))).Code);
        Assert.Empty(_temporal.Decisions);
    }

    [Fact]
    public async Task A_budget_extension_rejection_carries_no_cap()
    {
        Open(Gate(GateKind.BudgetExtension) with { Budget = new BudgetRequestInfo(18.40m, 4.10m, 10m, 20m, 20m) }, RiskTier.Medium);

        Assert.Equal("submitted", (await DecideAsync(User(stepUpContexts: []), Form(DecisionKind.Reject, newCap: 30m))).Code);
        Assert.Null(Submitted.NewCapUsd);
    }

    private TrustedKeys Keys => new([_actorKey.ToTrustedKey(Now.AddHours(-1), Now.AddDays(1))]);

    private static GateView Gate(GateKind kind) => new(GateId, kind, GateStatus.Open, "nonce-1", 1, Digest, Now.AddHours(-1), 0, []);

    private void Open(GateView gate, RiskTier tier)
    {
        _temporal.Gates[gate.GateId] = gate;
        _temporal.Statuses[CaseId] = new CaseStatus { CaseId = CaseId, Tenant = "ssi-core", State = CaseStateName.AwaitingApproval, Tier = tier };
    }

    private Task<DecisionOutcome> DecideAsync(ClaimsPrincipal user, DecisionForm form) =>
        _commands.DecideAsync(new DefaultHttpContext { User = user }, form, TestContext.Current.CancellationToken);

    private static DecisionForm Form(DecisionKind decision, string? option = null, string? reason = null, bool overlapAck = false, bool quarantineAck = false,
        decimal? newCap = null) => new()
    {
        CaseId = CaseId,
        GateNumber = 1,
        Nonce = "nonce-1",
        PlanVersion = 1,
        PlanSha256 = Digest,
        Decision = decision,
        Option = option,
        Reason = reason,
        OverlapAcknowledged = overlapAck,
        QuarantineAcknowledged = quarantineAck,
        NewCapUsd = newCap,
    };

    /// <summary>A signed-in approver who signed in with MFA a minute ago, satisfying <paramref name="stepUpContexts"/>.</summary>
    private ClaimsPrincipal User(string[] stepUpContexts)
    {
        var claims = new List<Claim>
        {
            new(PortalClaims.ObjectId, ApproverOid),
            new(PortalClaims.AuthTime, _time.GetUtcNow().AddMinutes(-1).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)),
            new(PortalClaims.AuthMethods, "mfa"),
        };
        claims.AddRange(stepUpContexts.Select(c => new Claim(PortalClaims.AuthContexts, c)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
    }

    public void Dispose()
    {
        _actorKey.Dispose();
        _killSwitchKey.Dispose();
        _bot.Dispose();
    }
}
