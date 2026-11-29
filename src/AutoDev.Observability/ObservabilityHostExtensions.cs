using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Temporalio.Extensions.OpenTelemetry;

namespace AutoDev.Observability;

/// <summary>Host wiring for traces, metrics, logs and health (spec Sections 7 and 11.5).</summary>
public static class ObservabilityHostExtensions
{
    /// <summary>The Anthropic SDK's ActivitySource pattern (its spans are metadata-only; the content mode is set in code).</summary>
    public const string AnthropicSourcePattern = "com.anthropic.sdk.csharp*";

    /// <summary>
    /// Adds OpenTelemetry (resource, traces, metrics and logs over OTLP, with the scrubbing processors before the
    /// exporters), the Temporal and Anthropic sources, the <c>AutoDev.Temporal</c> meter and a liveness check. Fails
    /// start-up when an <c>ANTHROPIC_OPEN_TELEMETRY*</c> variable is set. The OTLP endpoint comes from the standard
    /// <c>OTEL_EXPORTER_OTLP_*</c> variables.
    /// </summary>
    public static IHostApplicationBuilder AddAutoDevObservability(this IHostApplicationBuilder builder, string serviceName)
    {
        TelemetryGuards.FailIfAnthropicOtelVariablesPresent(Environment.GetEnvironmentVariables());
        ExceptionTagSanitizer.EnsureRegistered();
        string version = builder.Configuration["BUILD_ID"]
            ?? Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? "dev";
        string environment = builder.Configuration["AutoDev:Environment"] ?? builder.Environment.EnvironmentName;
        string? tenant = builder.Configuration["AutoDev:Tenant"];

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource =>
            {
                resource.AddService(serviceName, serviceVersion: version);
                var attributes = new List<KeyValuePair<string, object>> { new("deployment.environment.name", environment) };
                if (tenant is not null) attributes.Add(new(TelemetryAttributes.Tenant, tenant));
                resource.AddAttributes(attributes);
            })
            .WithTracing(tracing => tracing
                .AddSource(AutoDevTelemetry.Name)
                .AddSource(TracingInterceptor.ClientSource.Name, TracingInterceptor.WorkflowsSource.Name, TracingInterceptor.ActivitiesSource.Name)
                .AddSource(AnthropicSourcePattern)
                // VERIFY(spec §11.5): exception recording off for ASP.NET Core and HttpClient (option names checked against 1.21.0).
                .AddAspNetCoreInstrumentation(o => o.RecordException = false)
                .AddHttpClientInstrumentation(o => o.RecordException = false)
                .AddProcessor(new CaseLinkProcessor())
                .AddProcessor(new ExceptionScrubbingProcessor())
                .AddOtlpExporter())
            .WithMetrics(metrics => metrics
                .AddMeter(AutoDevTelemetry.Name, TemporalTelemetry.MeterName)
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddOtlpExporter());

        builder.Logging.AddOpenTelemetry(logging =>
        {
            logging.IncludeScopes = true;
            logging.IncludeFormattedMessage = true;
            logging.AddProcessor(new ExceptionScrubbingLogProcessor());
            logging.AddOtlpExporter();
        });
        if (builder.Environment.IsDevelopment()) builder.Logging.AddJsonConsole();

        builder.Services.AddHealthChecks().AddCheck("self", () => HealthCheckResult.Healthy(), [HealthTags.Live]);
        return builder;
    }

    /// <summary>Maps <c>/healthz</c> (liveness: <see cref="HealthTags.Live"/>) and <c>/readyz</c> (readiness: <see cref="HealthTags.Ready"/>).</summary>
    public static IEndpointRouteBuilder MapAutoDevHealth(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapHealthChecks("/healthz", new HealthCheckOptions { Predicate = check => check.Tags.Contains(HealthTags.Live) });
        endpoints.MapHealthChecks("/readyz", new HealthCheckOptions { Predicate = check => check.Tags.Contains(HealthTags.Ready) });
        return endpoints;
    }
}
