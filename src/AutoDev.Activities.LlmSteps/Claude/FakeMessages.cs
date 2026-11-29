using System.Text.Json;
using System.Text.Json.Nodes;
using Anthropic.Models.Messages;

namespace AutoDev.Activities.LlmSteps.Claude;

/// <summary>Builds canned Messages API responses for the scripted model (Local mode and tests), in the wire format.</summary>
public static class FakeMessages
{
    /// <summary>A response with the given content blocks and usage.</summary>
    public static Message Create(string stopReason, IEnumerable<JsonObject> content, FakeUsage? usage = null, JsonObject? stopDetails = null)
    {
        FakeUsage u = usage ?? new FakeUsage();
        var message = new JsonObject
        {
            ["id"] = "msg_scripted",
            ["type"] = "message",
            ["role"] = "assistant",
            ["model"] = "claude-opus-5-5",
            ["content"] = new JsonArray(content.Select(c => (JsonNode)c).ToArray()),
            ["stop_reason"] = stopReason,
            ["stop_sequence"] = null,
            ["stop_details"] = stopDetails,
            ["usage"] = new JsonObject
            {
                ["input_tokens"] = u.Input,
                ["output_tokens"] = u.Output,
                ["cache_read_input_tokens"] = u.CacheRead,
                ["cache_creation_input_tokens"] = u.CacheWrite5m + u.CacheWrite1h,
                ["cache_creation"] = new JsonObject { ["ephemeral_5m_input_tokens"] = u.CacheWrite5m, ["ephemeral_1h_input_tokens"] = u.CacheWrite1h },
            },
        };
        return JsonSerializer.Deserialize<Message>(message.ToJsonString())!;
    }

    /// <summary>An <c>end_turn</c> response with one text block (structured output JSON for steps).</summary>
    public static Message Text(string text, FakeUsage? usage = null) => Create("end_turn", [TextBlock(text)], usage);

    /// <summary>A <c>tool_use</c> response, preceded by a signed (empty) thinking block as Opus 5.5 returns it.</summary>
    public static Message ToolUse(string id, string name, object input, FakeUsage? usage = null) =>
        Create("tool_use", [Thinking("sig_" + id), ToolUseBlock(id, name, input)], usage);

    /// <summary>A refusal with its category.</summary>
    public static Message Refusal(string category, FakeUsage? usage = null) =>
        Create("refusal", [], usage, new JsonObject { ["type"] = "refusal", ["category"] = category, ["explanation"] = "scripted refusal" });

    public static JsonObject TextBlock(string text) => new() { ["type"] = "text", ["text"] = text };

    public static JsonObject Thinking(string signature) => new() { ["type"] = "thinking", ["thinking"] = "", ["signature"] = signature };

    public static JsonObject ToolUseBlock(string id, string name, object input) =>
        new() { ["type"] = "tool_use", ["id"] = id, ["name"] = name, ["input"] = JsonSerializer.SerializeToNode(input) };
}
