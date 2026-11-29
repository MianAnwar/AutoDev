using Anthropic.Models.Messages;

namespace AutoDev.Activities.LlmSteps.Prompting;

/// <summary>Case artifacts rendered as user-turn blocks, with their size for the token estimate.</summary>
public sealed record RenderedInputs(List<ContentBlockParam> Blocks, long Characters);
