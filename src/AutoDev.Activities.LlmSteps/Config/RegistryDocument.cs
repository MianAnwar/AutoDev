namespace AutoDev.Activities.LlmSteps.Config;

/// <summary>The YAML shape of <c>autodev-config/registry.yaml</c>.</summary>
internal sealed class RegistryDocument
{
    public string Version { get; set; } = "";

    public string Charter { get; set; } = "";

    public List<StepEntry> Steps { get; set; } = [];

    public List<AgentEntry> Agents { get; set; } = [];

    internal sealed class StepEntry
    {
        public string Id { get; set; } = "";

        public string Version { get; set; } = "";

        public string Prompt { get; set; } = "";

        public string Schema { get; set; } = "";

        /// <summary>5m (default) or 1h; 1h is justified from the cache dashboard (spec Section 5.1).</summary>
        public string CacheTtl { get; set; } = "5m";

        public Dictionary<string, FieldLimit> Limits { get; set; } = new(StringComparer.Ordinal);
    }

    internal sealed class AgentEntry
    {
        public string Id { get; set; } = "";

        public string Version { get; set; } = "";

        public string Prompt { get; set; } = "";

        public string SubmitSchema { get; set; } = "";
    }
}
