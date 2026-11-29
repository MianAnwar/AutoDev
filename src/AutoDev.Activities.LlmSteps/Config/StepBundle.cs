using System.Text.Json;
using AutoDev.Contracts.Catalog;

namespace AutoDev.Activities.LlmSteps.Config;

/// <summary>One versioned LLM step: frozen system text, output schema and code-enforced limits (spec Sections 5.1 and 5.2).</summary>
/// <param name="SystemText">The charter plus the step prompt: trusted configuration only.</param>
/// <param name="PromptSha256">Hash of system text and schema, stamped on spans and manifests.</param>
public sealed record StepBundle(
    LlmStepDefinition Definition,
    string Version,
    string SystemText,
    IReadOnlyDictionary<string, JsonElement> Schema,
    IReadOnlyDictionary<string, FieldLimit> Limits,
    bool OneHourCache,
    string PromptSha256);
