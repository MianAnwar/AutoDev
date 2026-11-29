using Microsoft.Extensions.Options;

namespace AutoDev.Policy;

/// <summary>Loads the policy directory once at start-up and fails fast when it is invalid (spec Section 8.10).</summary>
public sealed class FilePolicySource(IOptions<PolicyOptions> options) : IPolicySource
{
    private readonly Lazy<PolicyBundle> _bundle = new(() => PolicyLoader.LoadDirectory(options.Value.PolicyPath));

    /// <inheritdoc />
    public PolicyBundle Current => _bundle.Value;
}
