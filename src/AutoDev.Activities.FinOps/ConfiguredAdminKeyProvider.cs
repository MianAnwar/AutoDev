using Microsoft.Extensions.Options;

namespace AutoDev.Activities.FinOps;

/// <summary>Local mode: the Admin key from user-secrets (an eval organization key, never production).</summary>
public sealed class ConfiguredAdminKeyProvider(IOptions<FinOpsOptions> options) : IAdminKeyProvider
{
    /// <inheritdoc />
    public Task<string> GetAsync(string tenant, CancellationToken cancellationToken = default) =>
        Task.FromResult(options.Value.AdminKey ?? throw new InvalidOperationException("AutoDev:FinOps:AdminKey is not set"));
}
