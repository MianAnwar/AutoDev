using System.Text.Json;
using AutoDev.Contracts.Catalog;

namespace AutoDev.Activities.LlmSteps.Config;

/// <summary>One versioned agent bundle: system text and the strict schema of its terminal <c>submit_*</c> tool (spec Section 5.3).</summary>
public sealed record AgentBundle(
    AgentDefinition Definition,
    string Version,
    string SystemText,
    JsonElement SubmitSchema,
    string PromptSha256);
