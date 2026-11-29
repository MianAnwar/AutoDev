using System.Globalization;

// Request and response records of IArtifactFactsActivities (spec Sections 4.4 and 5.2).
namespace AutoDev.Contracts.Activities;

/// <summary>Input of <c>ReadArtifactFacts</c>.</summary>
/// <param name="Artifact">A structured step artifact such as <c>intake.case_brief</c> or <c>plan.options</c>.</param>
/// <param name="OptionId">For <c>plan.options</c>: the option whose scope to expand (null: the recommended one).</param>
/// <param name="Pin">For <c>plan.options</c>: the SHA at which scope globs are expanded into an explicit file list.</param>
public sealed record ArtifactFactsRequest(ArtifactRef Artifact, string? OptionId = null, RepoPin? Pin = null);

/// <summary>
/// Result of <c>ReadArtifactFacts</c>: metadata-only facts read from a step artifact. <see cref="Values"/> holds
/// allowlisted keys from <see cref="FactKeys"/>; plan facts also carry the expanded scope.
/// </summary>
public sealed record ArtifactFacts(
    IReadOnlyDictionary<string, string> Values,
    IReadOnlyList<string> ScopePaths,
    IReadOnlyList<string> NewFiles,
    IReadOnlyList<string> Dependencies)
{
    /// <summary>No facts.</summary>
    public static ArtifactFacts Empty { get; } = new(new Dictionary<string, string>(), [], [], []);

    /// <summary>The value of <paramref name="key"/>, or null.</summary>
    public string? Get(string key) => Values.TryGetValue(key, out string? value) ? value : null;

    /// <summary>True when <paramref name="key"/> is <c>true</c>.</summary>
    public bool Flag(string key) => string.Equals(Get(key), "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>The numeric value of <paramref name="key"/>, or <paramref name="fallback"/>.</summary>
    public double Number(string key, double fallback = 0) =>
        double.TryParse(Get(key), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : fallback;
}

/// <summary>The allowlisted fact keys of <see cref="ArtifactFacts"/> (spec Section 5.2 output schemas).</summary>
public static class FactKeys
{
    /// <summary><c>intake.case_brief.kind</c>: bug, feature, question or other.</summary>
    public const string Kind = "kind";

    /// <summary><c>intake.duplicate_verdict</c>: the existing case or Jira key.</summary>
    public const string DuplicateOf = "duplicateOf";

    /// <summary><c>intake.duplicate_verdict</c>: confidence from 0 to 1.</summary>
    public const string Confidence = "confidence";

    /// <summary><c>plan.critique</c> or <c>review.findings</c>: true when a blocking finding remains.</summary>
    public const string Blocking = "blocking";

    /// <summary><c>plan.options</c>: the recommended option ID.</summary>
    public const string RecommendedOption = "recommendedOption";

    /// <summary><c>plan.options</c>: the pre-flight estimate in USD.</summary>
    public const string EstimateUsd = "estimateUsd";

    /// <summary><c>plan.options</c>: the estimated changed lines of the option.</summary>
    public const string EstimatedLines = "estimatedLines";

    /// <summary><c>ci.triage.class</c>: flaky, infrastructure, caused_by_change or pre_existing.</summary>
    public const string CiClass = "class";

    /// <summary><c>intake.safety_flags.injection</c>: true when the screen judged the message an injection attempt.</summary>
    public const string Injection = "injection";

    /// <summary><c>intake.safety_flags.riskDelta</c>: 0 or 1, the tier raise the screen asks for.</summary>
    public const string RiskDelta = "riskDelta";

    /// <summary>Every key; an implementation returns no other key.</summary>
    public static IReadOnlyList<string> All { get; } = [Kind, DuplicateOf, Confidence, Blocking, RecommendedOption, EstimateUsd, EstimatedLines, CiClass, Injection, RiskDelta];
}
