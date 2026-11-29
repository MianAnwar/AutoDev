using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Tests.Support;

namespace AutoDev.Contracts.Tests.Catalog;

/// <summary>The activities phase 3 added: where they run, and that an unimplemented one fails loudly instead of faking.</summary>
public sealed class IntegrationActivityTests
{
    [Theory]
    [InlineData(ActivityNames.ReadArtifactFacts, typeof(IArtifactFactsActivities), nameof(ActivityOptionsCatalog.ArtifactIo))]
    [InlineData(ActivityNames.RenderProvenance, typeof(IArtifactActivities), nameof(ActivityOptionsCatalog.ArtifactIo))]
    [InlineData(ActivityNames.BuildCiSummary, typeof(IWorkContextActivities), nameof(ActivityOptionsCatalog.Redaction))]
    public void New_activities_run_on_the_integrations_queue_for_g2(string name, Type iface, string options)
    {
        ActivityDescriptor activity = ActivityCatalog.Get(name);
        Assert.Equal((iface, TaskQueues.Integrations, options, ImplementingGroups.Integrations),
            (activity.Interface, activity.TaskQueue, activity.OptionsName, activity.ImplementedBy));
    }

    [Fact]
    public async Task Activities_g2_has_not_implemented_yet_throw_a_todo_instead_of_faking()
    {
        IArtifactActivities artifacts = new Unimplemented();
        IWorkContextActivities workContext = new Unimplemented();
        ProvenanceRequest provenance = new(Samples.Scope, 1, Samples.Sha, ["oid-chen"], Samples.Ref("impl.changeset"));
        CiSummaryRequest ci = new(Samples.Scope, Samples.Pr, 7001, Samples.Pin.BaseSha);

        var renderError = await Assert.ThrowsAsync<NotImplementedException>(() => artifacts.RenderProvenanceAsync(provenance));
        var ciError = await Assert.ThrowsAsync<NotImplementedException>(() => workContext.BuildCiSummaryAsync(ci));
        Assert.StartsWith("TODO(spec §6.5)", renderError.Message);
        Assert.StartsWith("TODO(spec §2.3 row 30)", ciError.Message);
    }

    /// <summary>An implementation written before phase 3: it does not override the new members.</summary>
    private sealed class Unimplemented : IArtifactActivities, IWorkContextActivities
    {
        public Task<ArtifactRef> WriteManifestAsync(AttemptManifestRequest request) => throw new NotSupportedException();
        public Task<ArtifactRef> WriteGateDecisionAsync(GateDecisionRecord record) => throw new NotSupportedException();
        public Task<ArtifactRef> BuildEscalationPackageAsync(EscalationPackageRequest request) => throw new NotSupportedException();
        public Task MarkSupersededAsync(SupersedeRequest request) => throw new NotSupportedException();
        public Task<DuplicateCandidates> SearchDuplicateCandidatesAsync(DuplicateSearchRequest request) => throw new NotSupportedException();
        public Task<OverlapReport> FindOverlappingWorkAsync(OverlapRequest request) => throw new NotSupportedException();
        public Task<ReviewComments> CollectReviewCommentsAsync(ReviewCommentsRequest request) => throw new NotSupportedException();
        public Task<RevisionRequestResult> BuildRevisionRequestAsync(RevisionBuildRequest request) => throw new NotSupportedException();
    }
}
