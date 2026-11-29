using System.Text;
using AutoDev.Activities.Integrations.Artifacts;
using AutoDev.Activities.Tests.TestKit;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Data.Artifacts;
using Temporalio.Exceptions;

namespace AutoDev.Activities.Tests.Artifacts;

/// <summary><c>RenderProvenance</c> (spec Section 6.5): a deterministic block built from facts and manifests only.</summary>
public sealed class ProvenanceTests
{
    private const string PlanSha = "3f9a1c27b0d4e5f60718293a4b5c6d7e8f9012345678901234567890abcdef12";
    private readonly TestStores _stores = new();

    private ArtifactActivities Activities() =>
        new(_stores.Writer, _stores.Artifacts, _stores.Ledger, new ProvenanceRenderer(_stores.Artifacts, new TestDirectory()), _stores.Time);

    private async Task<ArtifactRef> PutAsync(string type, ManifestProducer producer, string content, string phase = "40-implement", string attempt = "a2")
    {
        var write = new ArtifactWrite(TestStores.Scope(phase, attempt), type, producer, _stores.Time.GetUtcNow());
        return (await _stores.Artifacts.PutAsync(write, Encoding.UTF8.GetBytes(content), TestContext.Current.CancellationToken)).Ref;
    }

    private async Task<ProvenanceRequest> RequestAsync(IReadOnlyList<string>? approvers = null, string? jiraKey = "TK-4211")
    {
        ArtifactRef changeset = await PutAsync(ArtifactTypes.ImplChangeset, new ManifestProducer("activity", "ExtractChangeset", "1.0.0"), "--- a/x\n+++ b/x\n");
        ArtifactRef result = await PutAsync(ArtifactTypes.ImplResult, new ManifestProducer("agent", "implementer", "3.2.0", Model: "claude-opus-5-5", Effort: "high"), "{}");
        ArtifactRef narrative = await PutAsync(ArtifactTypes.PrNarrative, new ManifestProducer("llm-step", "pr-narrator", "1.0.0", Model: "claude-opus-5-5", Effort: "low"),
            "Fix <!channel> @here fixes #12", "50-publish", "a1");
        ArtifactRef verify = await PutAsync(ArtifactTypes.VerifyReport, new ManifestProducer("activity", "RunVerification", "1.0.0"),
            """{"build":{"passed":true},"tests":{"passed":true,"total":414,"passedCount":414,"failed":0,"skipped":0},"failToPass":true,"changedExistingAssertions":[]}""",
            "45-verify", "a2");
        return new ProvenanceRequest(TestStores.Scope("50-publish", "a1"), 1, PlanSha, approvers ?? ["oid-mchen"], changeset, verify, [result, narrative],
            "2026.11.24.1+abc123", jiraKey);
    }

    [Fact]
    public async Task TheBlockHoldsFactsFromManifestsAndIsDeterministic()
    {
        ProvenanceRequest request = await RequestAsync();
        ArtifactRef first = await Activities().RenderProvenanceAsync(request);
        // Temporal dispatches through the interface: the class must override its default (throwing) body.
        ArtifactRef again = await ((IArtifactActivities)Activities()).RenderProvenanceAsync(request);
        Assert.Equal(first, again);
        Assert.Equal(ArtifactTypes.PrProvenance, first.Type);

        string block = Encoding.UTF8.GetString(await _stores.Artifacts.GetContentAsync(first, TestContext.Current.CancellationToken));
        Assert.Equal($"""
            **Provenance**
            - Case: `{TestStores.CaseId}`
            - Plan: v1, sha256 `{PlanSha}`
            - Approved by: `m.chen@example.test`
            - Agents and steps: `implementer@3.2.0` (`claude-opus-5-5`, effort `high`); `pr-narrator@1.0.0` (`claude-opus-5-5`, effort `low`)
            - Changeset: `impl.changeset` sha256 `{request.ChangesetRef.Sha256}`, attempt 2
            - Verification: build passed; 414 of 414 tests passed (0 failed, 0 skipped); fail-to-pass confirmed; changed existing assertions: 0
            - Policy: `2026.11.24.1+abc123`
            - Jira: TK-4211

            """.Replace("\r", "", StringComparison.Ordinal), block);
        // No model text reaches the block.
        Assert.DoesNotContain("@here", block, StringComparison.Ordinal);

        ArtifactManifest manifest = (await _stores.Artifacts.GetManifestAsync(first.Id, TestContext.Current.CancellationToken))!;
        Assert.Contains(manifest.Inputs, i => i.ArtifactId == request.ChangesetRef.Id);
        Assert.Contains(manifest.Inputs, i => i.ArtifactId == request.VerifyReportRef!.Id);
    }

    [Fact]
    public async Task AnUnknownApproverOrAnUnsafeJiraKeyFailsClosed()
    {
        var unknown = await Assert.ThrowsAsync<ApplicationFailureException>(async () => await Activities().RenderProvenanceAsync(await RequestAsync(["oid-nobody"])));
        Assert.Equal(ErrorTypes.BadRequest, unknown.ErrorType);
        var jira = await Assert.ThrowsAsync<ApplicationFailureException>(async () => await Activities().RenderProvenanceAsync(await RequestAsync(jiraKey: "fixes #12")));
        Assert.Equal(ErrorTypes.BadRequest, jira.ErrorType);
    }

    [Fact]
    public async Task AForgedChangesetRefIsRejected()
    {
        ProvenanceRequest request = await RequestAsync();
        var failure = await Assert.ThrowsAsync<ApplicationFailureException>(() =>
            Activities().RenderProvenanceAsync(request with { ChangesetRef = request.ChangesetRef with { Sha256 = new string('a', 64) } }));
        Assert.Equal(ErrorTypes.HashMismatch, failure.ErrorType);
    }
}
