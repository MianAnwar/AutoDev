namespace AutoDev.Activities.LlmSteps.Config;

/// <summary>The current <c>autodev-config</c> release, shared by the LLM steps and the agent harness.</summary>
public interface IConfigBundleSource
{
    /// <summary>The loaded release.</summary>
    ConfigBundle Current { get; }
}
