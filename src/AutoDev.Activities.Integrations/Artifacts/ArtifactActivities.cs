using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Audit;
using AutoDev.Contracts.Model;
using AutoDev.Data.Artifacts;
using AutoDev.Data.Ledger;

namespace AutoDev.Activities.Integrations.Artifacts;

/// <summary>
/// Artifact writes the workflows need (spec Sections 4.7, 6.1 to 6.4). Content-addressed and write-once through
/// <see cref="IArtifactStore"/>; a write-once location holding different content, or a failed hash check, is
/// non-retryable <c>HashMismatch</c> (Section 10.6, Artifact I/O).
/// </summary>
public sealed class ArtifactActivities(ArtifactWriter writer, IArtifactStore store, ILedgerStore ledger, ProvenanceRenderer provenance, TimeProvider time)
    : IArtifactActivities
{
    /// <inheritdoc />
    public Task<ArtifactRef> WriteManifestAsync(AttemptManifestRequest request) => GuardAsync(ct =>
        writer.PutJsonAsync(request.Scope, ArtifactTypes.CaseManifest, "WriteManifest", new
        {
            request.WorkflowId,
            request.RunId,
            request.OutcomeKind,
            artifacts = request.Artifacts.Select(a => new { a.Id, a.Sha256, a.Type }).ToList(),
        }, request.Artifacts, cancellationToken: ct));

    /// <inheritdoc />
    public Task<ArtifactRef> WriteGateDecisionAsync(GateDecisionRecord record) => GuardAsync(async ct =>
    {
        // Refs, hashes and signed tokens only; comments stay inbox refs (Sections 6.1 and 6.4).
        ArtifactRef decision = await writer.PutJsonAsync(record.Scope, ArtifactTypes.GateDecision, "WriteGateDecision", new
        {
            record.GateId,
            kind = record.Kind.ToString(),
            record.PlanVersion,
            record.PlanSha256,
            record.Nonce,
            status = record.Status.ToString(),
            decisions = record.Decisions.Select(d => new
            {
                actorOid = d.Actor?.EntraOid,
                actorRoles = d.Actor?.Roles.Select(r => r.ToString()).ToList(),
                tokenId = d.Actor?.TokenId,
                requestSha256 = d.Actor?.RequestSha256,
                decision = d.Decision.ToString(),
                d.Option,
                commentRef = d.CommentRef is { } c ? new { c.InboxId, c.BodySha256 } : null,
                d.At,
                d.ActorToken,
                d.NewCapUsd,
            }).ToList(),
        }, null, DataClasses.Decision, cancellationToken: ct);
        await ledger.AppendAsync(new LedgerEventInput(record.Scope.Tenant, record.Scope.CaseId, $"gate:{record.GateId}:{record.Nonce}:decision", ActorKind.System,
            "autodev-integrations", "gate.decided", decision.Id, decision.Sha256, null, null, null, time.GetUtcNow()), ct);
        return decision;
    });

    /// <inheritdoc />
    public Task<ArtifactRef> BuildEscalationPackageAsync(EscalationPackageRequest request) => GuardAsync(async ct =>
    {
        var parts = new List<object>();
        foreach (ArtifactRef part in request.PartialRefs)
        {
            ArtifactManifest? manifest = await store.GetManifestAsync(part.Id, ct);
            parts.Add(new { part.Id, part.Type, part.Sha256, phase = manifest?.Phase, attempt = manifest?.Attempt, createdAt = manifest?.CreatedAt });
        }
        return await writer.PutJsonAsync(request.Scope, ArtifactTypes.EscalationPackage, "BuildEscalationPackage", new
        {
            fromState = request.FromState.ToString(),
            request.ReasonCode,
            request.RefusalCategory,
            request.SpentUsd,
            partialArtifacts = parts,
        }, request.PartialRefs, cancellationToken: ct);
    });

    /// <inheritdoc />
    public Task MarkSupersededAsync(SupersedeRequest request) => GuardAsync(async ct =>
    {
        int changed = await store.MarkSupersededAsync(request.ArtifactIds, request.SupersededBy, ct);
        await ledger.AppendAsync(new LedgerEventInput(request.Tenant, request.CaseId, $"superseded:{request.SupersededBy}", ActorKind.System, "autodev-integrations",
            "artifact.superseded", request.SupersededBy, LedgerHasher.Sha256Hex(string.Join('\n', request.ArtifactIds.Order(StringComparer.Ordinal))), null, null, null,
            time.GetUtcNow()), ct);
        return changed;
    });

    /// <inheritdoc />
    public Task<ArtifactRef> RenderProvenanceAsync(ProvenanceRequest request) => GuardAsync(async ct =>
    {
        string block = await provenance.RenderAsync(request, ct);
        List<ArtifactRef> inputs = new[] { request.ChangesetRef, request.VerifyReportRef }.OfType<ArtifactRef>().Concat(request.Producers ?? [])
            .DistinctBy(a => a.Id).ToList();
        return await writer.PutTextAsync(request.Scope, ArtifactTypes.PrProvenance, "RenderProvenance", block, inputs, cancellationToken: ct);
    });

    private static async Task<T> GuardAsync<T>(Func<CancellationToken, Task<T>> body)
    {
        try
        {
            return await body(ActivityFailures.Token);
        }
        catch (Exception e) when (e is ArtifactHashMismatchException or ArtifactConflictException)
        {
            throw ActivityFailures.NonRetryable(ErrorTypes.HashMismatch);
        }
    }
}
