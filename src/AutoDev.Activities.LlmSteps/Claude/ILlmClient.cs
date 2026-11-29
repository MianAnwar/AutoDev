using Anthropic.Models.Messages;

namespace AutoDev.Activities.LlmSteps.Claude;

/// <summary>
/// The seam between AutoDev and the Claude Messages API (spec Sections 5.1 and 11.4). Requests and responses are the
/// official SDK types, so the harness keeps <c>ThinkingBlock.Signature</c> and the exact blocks. Failures are
/// <see cref="LlmCallException"/>; production goes through <see cref="AnthropicLlmClient"/>, tests and Local mode
/// through <see cref="ScriptedLlmClient"/>.
/// </summary>
public interface ILlmClient
{
    /// <summary>Sends one request (streamed when <see cref="LlmCallOptions.Stream"/>) and returns the complete message.</summary>
    Task<Message> CreateMessageAsync(MessageCreateParams request, LlmCallOptions options, CancellationToken cancellationToken);
}
