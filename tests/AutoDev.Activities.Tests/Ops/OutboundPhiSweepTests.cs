using AutoDev.Activities.Integrations.Ops;
using AutoDev.Activities.Tests.TestKit;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Model;
using AutoDev.Data.Artifacts;
using AutoDev.Data.KillSwitches;
using AutoDev.Data.Outbound;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoDev.Activities.Tests.Ops;

/// <summary>
/// <c>SweepOutboundPhi</c> (spec Section 6.4): pages the outbound-post store and re-scans each post's source artifact with
/// the current DLP policy; a hit is <c>phi.egressed</c>, which engages K2 for the tenant.
/// </summary>
public sealed class OutboundPhiSweepTests
{
    private readonly TestStores _stores = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class NoCases : ICaseVisibility
    {
        public IAsyncEnumerable<OpenCase> ListCandidatesAsync(DateTimeOffset enteredBefore, CancellationToken cancellationToken = default) => AsyncEnumerable.Empty<OpenCase>();
    }

    private OpsActivities Ops() => new(new NoCases(), _stores.Artifacts, _stores.Ledger, new LedgerAnchorService(_stores.Ledger, _stores.Blobs), _stores.Posts,
        _stores.Guardrails, _stores.Time, NullLogger<OpsActivities>.Instance);

    private async Task PostAsync(string eventKey, string text, bool withSource = true)
    {
        ArtifactRef source = await _stores.Writer.PutTextAsync(TestStores.Scope(), ArtifactTypes.IntakeRedacted, "test", text, cancellationToken: Ct);
        Assert.True(await _stores.OutboundPosts.RecordAsync(TestStores.Tenant, TestStores.CaseId, eventKey, OutboundTarget.ChatPost,
            $"slack:T0001/C0TIMEKEEP/{eventKey}", text, withSource ? source : null, Ct));
    }

    [Fact]
    public async Task APostWhoseSourceNowFailsDlpTripsK2()
    {
        await PostAsync("e1", "Overnight shift fix is ready for review.");
        await PostAsync("e2", "Payroll fails for employee with SSN 123-45-6789 on the export.");
        await PostAsync("e3", "Posted without a source artifact.", withSource: false);
        // A retried side effect is recorded once.
        Assert.False(await _stores.OutboundPosts.RecordAsync(TestStores.Tenant, TestStores.CaseId, "e1", OutboundTarget.ChatPost, "slack:x", "x", null, Ct));

        DateTimeOffset now = _stores.Time.GetUtcNow();
        PhiSweepResult result = await Ops().SweepOutboundPhiAsync(new PhiSweepRequest(TestStores.Tenant, now.AddDays(-1), now.AddMinutes(1)));

        Assert.Equal((2, 1, true), (result.Scanned, result.Hits, result.KillSwitchTripped));
        Assert.Equal([TestStores.CaseId], result.CaseIds);
        Assert.Contains(await _stores.KillSwitches.GetActiveAsync(Ct), s => s.Level == PauseLevel.K2);
    }

    [Fact]
    public async Task APostOfACaseWhoseIntakeHadPhiIsRescannedInAPatientContext()
    {
        // Finding HYG-6: a unit name is a quasi-identifier once the case's intake held PHI.
        await PostAsync("e1", "The fix for ICU night shifts is ready for review.");
        DateTimeOffset now = _stores.Time.GetUtcNow();
        Assert.Equal(0, (await Ops().SweepOutboundPhiAsync(new PhiSweepRequest(TestStores.Tenant, now.AddDays(-1), now.AddMinutes(1)))).Hits);

        await _stores.Guardrails.RecordAsync(new GuardrailEventRequest(TestStores.Tenant, TestStores.CaseId, GuardrailEventType.PhiIn, "raw-1", now), Ct);
        PhiSweepResult result = await Ops().SweepOutboundPhiAsync(new PhiSweepRequest(TestStores.Tenant, now.AddDays(-1), now.AddMinutes(1)));
        Assert.Equal((1, 1), (result.Scanned, result.Hits));
    }

    [Fact]
    public async Task ACommitIsRescannedFromItsChangesetAddedLinesOnly()
    {
        // Finding HYG-2: the Writer records each commit with its impl.changeset; the sweep re-scans what the commit added.
        async Task CommitAsync(string eventKey, string diff)
        {
            ArtifactRef changeset = await _stores.Writer.PutTextAsync(TestStores.Scope("40-implement"), ArtifactTypes.ImplChangeset, "test", diff, cancellationToken: Ct);
            Assert.True(await _stores.Posts.RecordAsync(new OutboundPost(TestStores.Tenant, TestStores.CaseId, eventKey, OutboundTarget.Commit,
                $"github:ssi-autodev/timekeeping-api@{eventKey}", changeset.Sha256, _stores.Time.GetUtcNow(), changeset), Ct));
        }
        const string header = "diff --git a/tests/T.cs b/tests/T.cs\nindex 2a2a2a2..4c4c4c4 100644\n--- a/tests/T.cs\n+++ b/tests/T.cs\n@@ -1,2 +1,2 @@\n class T\n";
        await CommitAsync("c1", header + "-    // SSN 512-44-8790\n+    // owner: [PERSON_1]\n");
        await CommitAsync("c2", header + "-    // owner: [PERSON_1]\n+    // SSN 512-44-8790\n");

        DateTimeOffset now = _stores.Time.GetUtcNow();
        PhiSweepResult result = await Ops().SweepOutboundPhiAsync(new PhiSweepRequest(TestStores.Tenant, now.AddDays(-1), now.AddMinutes(1)));
        Assert.Equal((2, 1), (result.Scanned, result.Hits));
    }

    [Fact]
    public async Task ACleanWindowFindsNothing()
    {
        await PostAsync("e1", "Overnight shift fix is ready for review.");
        DateTimeOffset now = _stores.Time.GetUtcNow();
        PhiSweepResult result = await Ops().SweepOutboundPhiAsync(new PhiSweepRequest(TestStores.Tenant, now.AddDays(-1), now.AddMinutes(1)));
        Assert.Equal((1, 0, false), (result.Scanned, result.Hits, result.KillSwitchTripped));
    }
}
