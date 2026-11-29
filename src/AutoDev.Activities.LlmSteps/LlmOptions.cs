namespace AutoDev.Activities.LlmSteps;

/// <summary>Options bound from <c>AutoDev:Llm</c>.</summary>
public sealed class LlmOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "AutoDev:Llm";

    /// <summary>The mounted <c>autodev-config</c> release directory.</summary>
    public string ConfigPath { get; set; } = "";

    /// <summary><c>Anthropic</c> (the official SDK) or <c>Scripted</c> (Local mode and tests only).</summary>
    public string Client { get; set; } = "Scripted";

    /// <summary>The <c>autodev-llm-gateway</c> URL. Required in Production: workers never hold a Claude API key.</summary>
    public Uri? GatewayUrl { get; set; }

    /// <summary>SDK retries for 408, 409, 429 and 5xx (spec Section 10.3: 2, honoring <c>retry-after</c>).</summary>
    public int MaxRetries { get; set; } = 2;

    /// <summary>Per-request timeout of non-streaming steps, below the activity's 10-minute StartToClose (spec Section 5.2).</summary>
    public TimeSpan StepRequestTimeout { get; set; } = TimeSpan.FromMinutes(8);

    /// <summary>Local mode: a directory of canned responses (<c>{step-or-agent}.json</c>) for the scripted client.</summary>
    public string? LocalScriptPath { get; set; }
}
