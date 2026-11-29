using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AutoDev.Contracts.Catalog;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace AutoDev.Activities.LlmSteps.Config;

/// <summary>
/// Loads <c>autodev-config</c> (spec Sections 5.1, 5.2, 8.10 and 11.1). It refuses a release that misses a catalog step
/// or agent, whose schema has an open object, or whose step ceiling cannot cover the worst-case reservation, so the
/// reservation really caps every call.
/// </summary>
public static class ConfigBundleLoader
{
    private static readonly IDeserializer Yaml = new DeserializerBuilder().WithNamingConvention(CamelCaseNamingConvention.Instance).Build();

    /// <summary>Loads the release in <paramref name="directory"/>.</summary>
    // TODO(spec §8.10): verify the signed config release before loading in Production.
    public static ConfigBundle Load(string directory)
    {
        string Read(string relative) => File.ReadAllText(Path.Combine(directory, relative));
        RegistryDocument registry = Yaml.Deserialize<RegistryDocument>(Read("registry.yaml"))
            ?? throw new InvalidDataException("registry.yaml is empty");
        string charter = Read(registry.Charter);

        var steps = new Dictionary<string, StepBundle>(StringComparer.Ordinal);
        foreach (RegistryDocument.StepEntry entry in registry.Steps)
        {
            LlmStepDefinition definition = LlmStepCatalog.Get(entry.Id);
            if (definition.MaxInputTokens() <= 0)
                throw new InvalidDataException($"Step {entry.Id}: its ${definition.UsdCeiling} ceiling does not cover max_tokens");
            string system = $"{charter}\n\n{Read(entry.Prompt)}";
            string schemaText = Read(entry.Schema);
            Dictionary<string, JsonElement> schema = ParseSchema(schemaText, entry.Schema);
            bool oneHour = entry.CacheTtl switch { "5m" => false, "1h" => true, _ => throw new InvalidDataException($"Step {entry.Id}: cacheTtl must be 5m or 1h") };
            steps[entry.Id] = new StepBundle(definition, entry.Version, system, schema, entry.Limits, oneHour, Sha256(system + "\n" + schemaText));
        }
        foreach (LlmStepDefinition step in LlmStepCatalog.All.Where(s => !steps.ContainsKey(s.Id)))
            throw new InvalidDataException($"registry.yaml misses step {step.Id}");

        var agents = new Dictionary<string, AgentBundle>(StringComparer.Ordinal);
        foreach (RegistryDocument.AgentEntry entry in registry.Agents)
        {
            AgentDefinition definition = AgentCatalog.All.FirstOrDefault(a => a.Name == entry.Id)
                ?? throw new InvalidDataException($"Agent {entry.Id} is not in the catalog");
            string system = $"{charter}\n\n{Read(entry.Prompt)}";
            string schemaText = Read(entry.SubmitSchema);
            JsonElement schema = JsonSerializer.SerializeToElement(ParseSchema(schemaText, entry.SubmitSchema));
            agents[entry.Id] = new AgentBundle(definition, entry.Version, system, schema, Sha256(system + "\n" + schemaText));
        }
        foreach (AgentDefinition agent in AgentCatalog.All.Where(a => !agents.ContainsKey(a.Name)))
            throw new InvalidDataException($"registry.yaml misses agent {agent.Name}");

        var guides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string reposRoot = Path.Combine(directory, "repos");
        if (System.IO.Directory.Exists(reposRoot))
        {
            foreach (string guide in System.IO.Directory.EnumerateFiles(reposRoot, "guide.md", SearchOption.AllDirectories))
            {
                string repo = Path.GetRelativePath(reposRoot, Path.GetDirectoryName(guide)!).Replace('\\', '/');
                guides[repo] = File.ReadAllText(guide);
            }
        }
        return new ConfigBundle(registry.Version, steps, agents, guides);
    }

    // The API receives the schema without $comment; every object must be closed (spec Section 5.1).
    private static Dictionary<string, JsonElement> ParseSchema(string text, string name)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        RequireClosedObjects(document.RootElement, name);
        return document.RootElement.EnumerateObject()
            .Where(p => p.Name != "$comment")
            .ToDictionary(p => p.Name, p => p.Value.Clone(), StringComparer.Ordinal);
    }

    private static void RequireClosedObjects(JsonElement node, string name)
    {
        if (node.ValueKind == JsonValueKind.Object)
        {
            if (node.TryGetProperty("properties", out _) &&
                (!node.TryGetProperty("additionalProperties", out JsonElement closed) || closed.ValueKind != JsonValueKind.False))
                throw new InvalidDataException($"{name}: every object must set additionalProperties to false");
            foreach (JsonProperty property in node.EnumerateObject()) RequireClosedObjects(property.Value, name);
        }
        else if (node.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in node.EnumerateArray()) RequireClosedObjects(item, name);
        }
    }

    private static string Sha256(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
