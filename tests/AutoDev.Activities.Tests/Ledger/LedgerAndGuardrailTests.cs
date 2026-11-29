using AutoDev.Activities.Integrations.Artifacts;
using AutoDev.Activities.Integrations.Ledger;
using AutoDev.Activities.Tests.TestKit;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Audit;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Model;
using Temporalio.Exceptions;

namespace AutoDev.Activities.Tests.Ledger;

/// <summary>Ledger appends, transition recording and automatic kill-switch trips over the in-memory stores (spec Sections 8.7 and 8.8).</summary>
public sealed class LedgerAndGuardrailTests
{
    private readonly TestStores _stores = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private LedgerActivities Activities() => new(_stores.Ledger, _stores.Transitions, _stores.Time);

    [Fact]
    public async Task AppendIsIdempotentByEventKeyAndTheChainVerifies()
    {
        var input = new LedgerEventInput(TestStores.Tenant, TestStores.CaseId, "evt-1", ActorKind.System, "test", "case.started", "case/AD-2026-004211",
            null, null, null, null, _stores.Time.GetUtcNow());
        LedgerReceipt first = await Activities().AppendLedgerEventAsync(input);
        LedgerReceipt again = await Activities().AppendLedgerEventAsync(input);
        Assert.Equal((first.Seq, first.Hash, true), (again.Seq, again.Hash, again.AlreadyRecorded));
        Assert.True((await _stores.Ledger.VerifyAsync(TestStores.Tenant, Ct)).Valid);
    }

    [Fact]
    public async Task TransitionWritesLedgerReadModelAndOutbox()
    {
        var status = new CaseStatus { CaseId = TestStores.CaseId, Tenant = TestStores.Tenant, State = CaseStateName.Triaging, StateEnteredAt = _stores.Time.GetUtcNow() };
        var record = new CaseTransitionRecord(TestStores.Tenant, TestStores.CaseId, CaseStateName.Received, CaseStateName.Triaging, "outcome:Ready", "t-1",
            _stores.Time.GetUtcNow(), status);
        LedgerReceipt receipt = await Activities().RecordCaseTransitionAsync(record);
        LedgerReceipt retry = await Activities().RecordCaseTransitionAsync(record);

        Assert.True(retry.AlreadyRecorded);
        Assert.Equal(receipt.Seq, retry.Seq);
        Assert.Equal(CaseStateName.Triaging, (await _stores.ReadModel.GetAsync(TestStores.CaseId, Ct))!.State);
        Assert.Single(await _stores.Outbox.ReadUnpublishedAsync(10, Ct));
    }

    [Fact]
    public async Task GateReassignmentUsesTheSpecEventKey()
    {
        LedgerReceipt receipt = await Activities().RecordGateReassignedAsync(Samples.PlanGate(Samples.SlackThread));
        LedgerEntry entry = Assert.Single(await _stores.Ledger.ReadCaseAsync(TestStores.Tenant, TestStores.CaseId, Ct));
        Assert.Equal(($"gate:case/{TestStores.CaseId}/gate/1:reassigned:n-0001", receipt.Seq), (entry.EventKey, entry.Seq));
    }

    [Fact]
    public async Task FourInjectionSuspectedInAnHourTripK2ForTheRepo()
    {
        var repo = new RepoId("ssi", "timekeeping-api");
        GuardrailVerdict verdict = new(false);
        for (int i = 1; i <= 4; i++)
        {
            _stores.Time.Advance(TimeSpan.FromMinutes(5));
            verdict = await _stores.Guardrails.RecordAsync(new GuardrailEventRequest(TestStores.Tenant, TestStores.CaseId, GuardrailEventType.InjectionSuspected, $"i{i}",
                _stores.Time.GetUtcNow(), repo), Ct);
            if (i < 4) Assert.False(verdict.KillSwitchTripped);
        }
        Assert.Equal((true, PauseLevel.K2, KillSwitchScopeKind.Repo), (verdict.KillSwitchTripped, verdict.Level, verdict.Scope!.Kind));
        Assert.Single(await _stores.KillSwitches.GetActiveAsync(Ct));
    }

    [Fact]
    public async Task OldEventsAndRepeatedKeysDoNotCount()
    {
        var repo = new RepoId("ssi", "timekeeping-api");
        for (int i = 1; i <= 3; i++)
            await _stores.Guardrails.RecordAsync(new GuardrailEventRequest(TestStores.Tenant, TestStores.CaseId, GuardrailEventType.ScopeDrift, $"s{i}", _stores.Time.GetUtcNow(), repo), Ct);
        _stores.Time.Advance(TimeSpan.FromHours(2));
        GuardrailVerdict late = await _stores.Guardrails.RecordAsync(new GuardrailEventRequest(TestStores.Tenant, TestStores.CaseId, GuardrailEventType.ScopeDrift, "s4", _stores.Time.GetUtcNow(), repo), Ct);
        GuardrailVerdict repeat = await _stores.Guardrails.RecordAsync(new GuardrailEventRequest(TestStores.Tenant, TestStores.CaseId, GuardrailEventType.ScopeDrift, "s4", _stores.Time.GetUtcNow(), repo), Ct);
        Assert.False(late.KillSwitchTripped);
        Assert.False(repeat.KillSwitchTripped);
    }

    [Fact]
    public async Task SixDlpBlocksInAnHourTripK2ForTheTenant()
    {
        GuardrailVerdict verdict = new(false);
        for (int i = 1; i <= 6; i++)
            verdict = await _stores.Guardrails.RecordAsync(new GuardrailEventRequest(TestStores.Tenant, TestStores.CaseId, GuardrailEventType.DlpBlocked, $"d{i}", _stores.Time.GetUtcNow()), Ct);
        Assert.Equal((true, KillSwitchScopeKind.Tenant), (verdict.KillSwitchTripped, verdict.Scope!.Kind));
    }

    [Fact]
    public async Task PhiEgressedTripsK2Immediately()
    {
        GuardrailVerdict verdict = await _stores.Guardrails.RecordAsync(new GuardrailEventRequest(TestStores.Tenant, TestStores.CaseId, GuardrailEventType.PhiEgressed, "p1",
            _stores.Time.GetUtcNow(), ChannelKey: Samples.SlackThread.ThreadKey()), Ct);
        Assert.Equal((true, PauseLevel.K2, KillSwitchScopeKind.Channel), (verdict.KillSwitchTripped, verdict.Level, verdict.Scope!.Kind));
    }

    [Fact]
    public async Task GateDecisionIsWormAndHoldsNoText()
    {
        var activities = new ArtifactActivities(_stores.Writer, _stores.Artifacts, _stores.Ledger, new ProvenanceRenderer(_stores.Artifacts, new TestDirectory()), _stores.Time);
        var record = new AutoDev.Contracts.Activities.GateDecisionRecord(TestStores.Scope("30-gate"), $"case/{TestStores.CaseId}/gate/1", GateKind.PlanApproval, 1, "3f9a1c27",
            "n-0001", GateStatus.Approved, []);
        ArtifactRef decision = await activities.WriteGateDecisionAsync(record);
        Assert.Equal(decision, await activities.WriteGateDecisionAsync(record));
        Assert.True((await _stores.Index.FindAsync(decision.Id, Ct))!.Worm);
    }

    [Fact]
    public async Task ASecondDifferentManifestForTheAttemptIsRefused()
    {
        var activities = new ArtifactActivities(_stores.Writer, _stores.Artifacts, _stores.Ledger, new ProvenanceRenderer(_stores.Artifacts, new TestDirectory()), _stores.Time);
        await activities.WriteManifestAsync(new AttemptManifestRequest(TestStores.Scope("40-implement"), "case/AD-2026-004211/implement/a1", "run-1", [], "Done"));
        var failure = await Assert.ThrowsAsync<ApplicationFailureException>(() =>
            activities.WriteManifestAsync(new AttemptManifestRequest(TestStores.Scope("40-implement"), "case/AD-2026-004211/implement/a1", "run-2", [], "Incomplete")));
        Assert.Equal(ErrorTypes.HashMismatch, failure.ErrorType);
    }
}
