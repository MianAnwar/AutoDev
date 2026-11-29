using Microsoft.Extensions.Options;

namespace AutoDev.Activities.LlmSteps.Config;

/// <summary>Loads the mounted <c>autodev-config</c> release once and fails fast when it is invalid.</summary>
public sealed class FileConfigBundleSource(IOptions<LlmOptions> options) : IConfigBundleSource
{
    private readonly Lazy<ConfigBundle> _bundle = new(() => ConfigBundleLoader.Load(options.Value.ConfigPath));

    /// <inheritdoc />
    public ConfigBundle Current => _bundle.Value;
}
