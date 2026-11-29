using Microsoft.Extensions.Diagnostics.HealthChecks;
using Temporalio.Client;

namespace AutoDev.Workflows.Hosting;

/// <summary>Readiness: the worker's Temporal client is connected (tagged <c>HealthTags.Ready</c>).</summary>
public sealed class TemporalReadinessCheck(ITemporalClient client) : IHealthCheck
{
    /// <inheritdoc />
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(client.Connection.IsConnected ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("Temporal client not connected"));
}
