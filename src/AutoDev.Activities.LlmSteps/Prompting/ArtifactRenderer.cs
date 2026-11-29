using System.Text;
using Anthropic.Models.Messages;
using AutoDev.Contracts;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Model;
using AutoDev.Data.Artifacts;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Temporalio.Exceptions;

namespace AutoDev.Activities.LlmSteps.Prompting;

/// <summary>
/// Renders case artifacts for a model call (spec Sections 5.1 and 9.1). The trust label in each manifest decides the
/// form: <c>untrusted-derived</c> content is spotlighted as <c>&lt;untrusted source="artifact:{type}"&gt;</c>;
/// human-verified and trusted-config artifacts are fenced as <c>&lt;artifact&gt;</c>, with fence tags still neutralized.
/// <c>intake.quarantine</c>, any artifact of a <c>restricted</c>-container type, any manifest marked <c>phi</c> (or
/// data class <c>phi</c> or <c>raw-chat</c>) and any artifact without a manifest are never model inputs: the render
/// fails with a non-retryable <c>PolicyViolation</c> (finding HYG-3). The last block carries the case-artifact cache
/// breakpoint.
/// </summary>
public sealed class ArtifactRenderer(IArtifactStore artifacts, ILogger? logger = null)
{
    private readonly ILogger _logger = logger ?? NullLogger.Instance;

    /// <summary>Renders <paramref name="inputs"/> in order.</summary>
    public async Task<RenderedInputs> RenderAsync(IReadOnlyList<ArtifactRef> inputs, CancellationToken cancellationToken)
    {
        var blocks = new List<ContentBlockParam>();
        long characters = 0;
        foreach (ArtifactRef input in inputs)
        {
            ArtifactManifest? manifest = await artifacts.GetManifestAsync(input.Id, cancellationToken);
            if (RefusalReason(input, manifest) is { } reason)
            {
                LlmStepLog.RenderRefused(_logger, input.Type, input.Id, reason);
                throw new ApplicationFailureException($"Artifact of type {input.Type} is never a model input ({reason})",
                    errorType: ErrorTypes.PolicyViolation, nonRetryable: true);
            }
            TrustLabel trust = manifest!.Classification.Trust;
            string content = Encoding.UTF8.GetString(await artifacts.GetContentAsync(input, cancellationToken));
            string text = trust == TrustLabel.UntrustedDerived
                ? Spotlighting.Wrap($"artifact:{input.Type}", input.Id, content)
                : Spotlighting.Trusted($"artifact:{input.Type}", input.Id, TrustName(trust), content);
            characters += text.Length;
            blocks.Add(new TextBlockParam { Text = text });
        }
        if (blocks.Count > 0 && blocks[^1].TryPickText(out TextBlockParam? last))
            blocks[^1] = new TextBlockParam { Text = last.Text, CacheControl = new CacheControlEphemeral() };
        return new RenderedInputs(blocks, characters);
    }

    // The ref's type and the manifest's own type are both checked, so a mislabelled ref cannot smuggle a restricted artifact.
    private static string? RefusalReason(ArtifactRef input, ArtifactManifest? manifest)
    {
        if (manifest is null) return "no_manifest";
        if (input.Type == ArtifactTypes.IntakeQuarantine || manifest.Type == ArtifactTypes.IntakeQuarantine) return "quarantine";
        if (Restricted(input.Type) || Restricted(manifest.Type)) return "restricted";
        ManifestClassification classification = manifest.Classification;
        if (classification.Phi || classification.DataClass is DataClasses.Phi or DataClasses.RawChat) return "phi";
        return null;
    }

    private static bool Restricted(string type) => !ArtifactTypes.IsKnown(type) || ArtifactTypes.Info(type).Container == ArtifactContainer.Restricted;

    private static string TrustName(TrustLabel trust) => trust == TrustLabel.HumanVerified ? "human-verified" : "trusted-config";
}
