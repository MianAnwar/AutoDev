using System.Collections.Concurrent;
using System.Text.Json;
using Anthropic.Models.Messages;

namespace AutoDev.Activities.LlmSteps.Claude;

/// <summary>
/// A scripted model for Local mode and tests (spec Section 11.6): returns canned messages (for example canned
/// <c>tool_use</c> sequences) in order, or throws scripted failures. When the queue is empty it can read
/// <c>{scriptKey}.json</c> from a directory. It records every request so tests can assert the exact transcript.
/// </summary>
public sealed class ScriptedLlmClient(string? scriptDirectory = null) : ILlmClient
{
    private readonly ConcurrentQueue<Func<MessageCreateParams, CancellationToken, Task<Message>>> _script = new();
    private readonly ConcurrentQueue<(MessageCreateParams Request, LlmCallOptions Options)> _calls = new();

    /// <summary>Every request in order.</summary>
    public IReadOnlyList<(MessageCreateParams Request, LlmCallOptions Options)> Calls => _calls.ToList();

    /// <summary>Queues a response.</summary>
    public ScriptedLlmClient Enqueue(Message message) => Enqueue((_, _) => Task.FromResult(message));

    /// <summary>Queues a failure (an <see cref="LlmCallException"/> or any exception).</summary>
    public ScriptedLlmClient EnqueueFailure(Exception failure) => Enqueue((_, _) => Task.FromException<Message>(failure));

    /// <summary>Queues a custom responder (for example one that waits, to exercise heartbeats).</summary>
    public ScriptedLlmClient Enqueue(Func<MessageCreateParams, CancellationToken, Task<Message>> responder)
    {
        _script.Enqueue(responder);
        return this;
    }

    /// <inheritdoc />
    public async Task<Message> CreateMessageAsync(MessageCreateParams request, LlmCallOptions options, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _calls.Enqueue((request, options));
        if (_script.TryDequeue(out Func<MessageCreateParams, CancellationToken, Task<Message>>? next)) return await next(request, cancellationToken);
        string? file = scriptDirectory is null ? null : Path.Combine(scriptDirectory, options.ScriptKey + ".json");
        if (file is not null && File.Exists(file))
            return JsonSerializer.Deserialize<Message>(await File.ReadAllTextAsync(file, cancellationToken))
                ?? throw new InvalidDataException($"Scripted response {options.ScriptKey} is empty");
        throw new InvalidOperationException($"No scripted response for {options.ScriptKey}");
    }
}
