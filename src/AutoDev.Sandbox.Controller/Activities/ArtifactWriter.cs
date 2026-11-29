using System.Reflection;
using AutoDev.Contracts;
using AutoDev.Contracts.Artifacts;
using AutoDev.Data.Artifacts;

namespace AutoDev.Sandbox.Controller.Activities;

/// <summary>
/// Writes the sandbox artifacts (<c>repo.pin</c>, <c>repo.map</c>, <c>investigation.validation</c>, <c>impl.changeset</c>,
/// <c>repro.result</c>, <c>verify.report</c> and attachments) through the content-addressed store (spec Section 6),
/// with the producing activity and its inputs in the manifest. Repository content is classified <c>internal-code</c>.
/// </summary>
public sealed class ArtifactWriter(IArtifactStore store, TimeProvider time)
{
    private static readonly string Version =
        typeof(ArtifactWriter).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "dev";

    /// <summary>Stores <paramref name="content"/> and returns its ref.</summary>
    public async Task<ArtifactRef> WriteAsync(ArtifactScope scope, string type, string activity, ReadOnlyMemory<byte> content, IReadOnlyList<ArtifactRef>? inputs, CancellationToken cancellationToken)
    {
        (string? workflowId, string? runId) = ActivityScope.Workflow;
        var write = new ArtifactWrite(scope, type, new ManifestProducer("activity", activity, Version), time.GetUtcNow(), inputs,
            WorkflowId: workflowId, RunId: runId, DataClass: DataClasses.InternalCode);
        StoredArtifact stored = await store.PutAsync(write, content, cancellationToken);
        return stored.Ref;
    }
}
