using System.Diagnostics.Metrics;
using Temporalio.Extensions.DiagnosticSource;
using Temporalio.Runtime;

namespace AutoDev.Observability;

/// <summary>
/// Temporal SDK telemetry hookup (spec Section 11.5): SDK metrics flow through a .NET Meter named
/// <c>AutoDev.Temporal</c> via <see cref="CustomMetricMeter"/>, and clients use <see cref="AutoDevTracingInterceptor"/>.
/// A Temporal runtime is heavy and must be created once per process.
/// </summary>
public static class TemporalTelemetry
{
    /// <summary>The Meter name for Temporal SDK metrics.</summary>
    public const string MeterName = "AutoDev.Temporal";

    private static readonly Lazy<TemporalRuntime> SharedRuntime = new(() => CreateRuntime(new Meter(MeterName)));

    /// <summary>The process-wide runtime with SDK metrics on the <c>AutoDev.Temporal</c> meter.</summary>
    public static TemporalRuntime Runtime => SharedRuntime.Value;

    /// <summary>Creates a runtime whose SDK metrics go to <paramref name="meter"/>.</summary>
    public static TemporalRuntime CreateRuntime(Meter meter) => new(new TemporalRuntimeOptions
    {
        Telemetry = new TelemetryOptions { Metrics = new MetricsOptions { CustomMetricMeter = new CustomMetricMeter(meter) } },
    });

    /// <summary>The tracing interceptor for clients and workers (one trace per phase run).</summary>
    public static AutoDevTracingInterceptor CreateInterceptor() => new();
}
