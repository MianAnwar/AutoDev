using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Data.Artifacts;
using AutoDev.GitHubApps.Directory;

namespace AutoDev.Activities.Integrations.Artifacts;

/// <summary>
/// Renders the PR body's provenance block (spec Section 6.5) from facts and manifests only: case ID, plan version and
/// digest, approvers (UPNs), agent and step versions with model and effort, attempt, a verification summary as counts,
/// the published changeset's hash, the policy version and the Jira key. No model text enters it. Every value is checked
/// against a narrow token pattern and printed in a code span, so nothing in it can mention, link or close an issue; the
/// Jira key is the only issue reference. The Writer adds the AI disclosure (PrTemplates).
/// </summary>
public sealed partial class ProvenanceRenderer(IArtifactStore store, IPrincipalDirectory directory)
{
    /// <summary>The block's Markdown for <paramref name="request"/>; the same request always gives the same text.</summary>
    public async Task<string> RenderAsync(ProvenanceRequest request, CancellationToken cancellationToken)
    {
        ArtifactManifest changeset = await ManifestAsync(request.ChangesetRef, cancellationToken);
        var producers = new List<ManifestProducer> { changeset.Producer };
        foreach (ArtifactRef other in request.Producers ?? []) producers.Add((await ManifestAsync(other, cancellationToken)).Producer);
        var approvers = new List<string>();
        foreach (string oid in request.ApproverOids.Order(StringComparer.Ordinal))
            approvers.Add((await directory.FindAsync(oid, cancellationToken))?.Upn ?? throw ActivityFailures.NonRetryable(ErrorTypes.BadRequest));

        var text = new StringBuilder("**Provenance**\n");
        Line(text, "Case", Code(request.Scope.CaseId));
        Line(text, "Plan", $"v{request.PlanVersion.ToString(CultureInfo.InvariantCulture)}, sha256 {Code(request.PlanSha256)}");
        Line(text, "Approved by", approvers.Count == 0 ? "none" : string.Join(", ", approvers.Select(Code)));
        Line(text, "Agents and steps", Producers(producers));
        Line(text, "Changeset", $"{Code(request.ChangesetRef.Type)} sha256 {Code(changeset.Sha256)}, attempt {changeset.Attempt.ToString(CultureInfo.InvariantCulture)}");
        Line(text, "Verification", request.VerifyReportRef is { } report ? await VerificationAsync(report, cancellationToken) : "not run");
        if (request.PolicyVersion is { } policy) Line(text, "Policy", Code(policy));
        if (request.JiraKey is { } jira) Line(text, "Jira", JiraKey().IsMatch(jira) ? jira : throw ActivityFailures.NonRetryable(ErrorTypes.BadRequest));
        return text.ToString();
    }

    // Agents and LLM steps only, in first-seen order: name@version (model, effort).
    private static string Producers(List<ManifestProducer> producers)
    {
        List<string> rendered = producers.Where(p => p.Kind is "agent" or "llm-step")
            .Select(p => Code($"{p.Name}@{p.Version}") + (p.Model is null ? "" : $" ({Code(p.Model)}, effort {Code(p.Effort ?? "default")})"))
            .Distinct(StringComparer.Ordinal).ToList();
        return rendered.Count == 0 ? "none recorded" : string.Join("; ", rendered);
    }

    // verify.report as counts (G5's RunVerification shape): build, tests, fail-to-pass and changed existing assertions.
    private async Task<string> VerificationAsync(ArtifactRef report, CancellationToken ct)
    {
        using JsonDocument document = JsonDocument.Parse(await store.GetContentAsync(report, ct));
        JsonElement root = document.RootElement;
        if (!root.TryGetProperty("build", out JsonElement build) || !root.TryGetProperty("tests", out JsonElement tests))
            throw ActivityFailures.NonRetryable(ErrorTypes.SchemaInvalid);
        string buildText = Flag(build, "passed") ? "build passed" : "build failed";
        string testText = $"{Count(tests, "passedCount")} of {Count(tests, "total")} tests passed ({Count(tests, "failed")} failed, {Count(tests, "skipped")} skipped)";
        string failToPass = root.TryGetProperty("failToPass", out JsonElement f) && f.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? (f.ValueKind == JsonValueKind.True ? "; fail-to-pass confirmed" : "; fail-to-pass not confirmed")
            : "";
        int changed = root.TryGetProperty("changedExistingAssertions", out JsonElement a) && a.ValueKind == JsonValueKind.Array ? a.GetArrayLength() : 0;
        return $"{buildText}; {testText}{failToPass}; changed existing assertions: {changed.ToString(CultureInfo.InvariantCulture)}";
    }

    private async Task<ArtifactManifest> ManifestAsync(ArtifactRef artifact, CancellationToken ct) =>
        await store.GetManifestAsync(artifact.Id, ct) is { } manifest && manifest.Sha256 == artifact.Sha256 && manifest.Type == artifact.Type
            ? manifest
            : throw ActivityFailures.NonRetryable(ErrorTypes.HashMismatch);

    private static void Line(StringBuilder text, string label, string value) => text.Append("- ").Append(label).Append(": ").Append(value).Append('\n');

    private static string Code(string value) => SafeToken().IsMatch(value) ? $"`{value}`" : throw ActivityFailures.NonRetryable(ErrorTypes.BadRequest);

    private static bool Flag(JsonElement element, string name) => element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.True;

    private static string Count(JsonElement element, string name) =>
        (element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int n) ? n : 0)
            .ToString(CultureInfo.InvariantCulture);

    // IDs, digests, versions, UPNs and model names: no spaces, backticks, angle brackets or markup.
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._@:/+=-]{0,199}$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex SafeToken();

    [GeneratedRegex(@"^[A-Z][A-Z0-9]{1,9}-\d{1,9}$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex JiraKey();
}
