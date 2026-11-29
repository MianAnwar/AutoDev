using AutoDev.Contracts.Temporal;
using AutoDev.Observability;
using AutoDev.Workflows.Phases;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Temporalio.Client;
using Temporalio.Common;
using Temporalio.Extensions.Hosting;
using Temporalio.Worker;

namespace AutoDev.Workflows.Hosting;

/// <summary>
/// Generic Host wiring for the workflow workers (spec Sections 4.8 and 11.5): the Temporal client with the AES-GCM data
/// converter and the tracing interceptor, and a hosted worker on one task queue with Worker Versioning
/// (<c>WorkerDeploymentVersion(deployment, BUILD_ID)</c>, default Pinned; each type declares its own behavior).
/// </summary>
public static class WorkflowWorkerHosting
{
    /// <summary>
    /// Registers the client, the readiness check and a hosted worker for <paramref name="workflows"/> on
    /// <paramref name="taskQueue"/> in deployment <paramref name="deploymentName"/>. <c>AutoDev:Mode</c> = <c>Production</c>
    /// requires payload keys and fails start-up without settings; <c>Local</c> generates a dev key and allows the
    /// <see cref="ForkOwners"/> naming fallback.
    /// </summary>
    public static ITemporalWorkerServiceOptionsBuilder AddAutoDevWorkflowWorker(this IHostApplicationBuilder builder, string taskQueue,
        string deploymentName, IEnumerable<Type> workflows)
    {
        bool production = string.Equals(builder.Configuration["AutoDev:Mode"], "Production", StringComparison.OrdinalIgnoreCase);
        string buildId = builder.Configuration["BUILD_ID"] ?? (production ? throw new InvalidOperationException("BUILD_ID is not set") : "local");
        ForkOwners.LocalFallback = !production;                             // fixed before any workflow runs (Section 8.6)

        builder.Services.AddSingleton<IValidateOptions<TemporalHostOptions>>(new TemporalHostOptionsValidator(production));
        builder.Services.AddOptions<TemporalHostOptions>().Bind(builder.Configuration.GetSection(TemporalHostOptions.Section)).ValidateOnStart();

        // Bound and validated eagerly too: the client options are built before the host validates options.
        TemporalHostOptions options = builder.Configuration.GetSection(TemporalHostOptions.Section).Get<TemporalHostOptions>() ?? new TemporalHostOptions();
        ValidateOptionsResult validation = new TemporalHostOptionsValidator(production).Validate(null, options);
        if (validation.Failed) throw new OptionsValidationException(TemporalHostOptions.Section, typeof(TemporalHostOptions), validation.Failures);
        using ILoggerFactory startupLogs = LoggerFactory.Create(logging => logging.AddConsole());
        PayloadKeyRing keys = PayloadKeys.Load(options, production, startupLogs.CreateLogger(typeof(WorkflowWorkerHosting)));

        builder.Services.AddTemporalClient(client =>
        {
            client.TargetHost = options.Host;
            client.Namespace = options.Namespace;
            client.Interceptors = [TemporalTelemetry.CreateInterceptor()];   // one trace per phase run (Section 7.2)
            client.Runtime = TemporalTelemetry.Runtime;
            client.DataConverter = AutoDevDataConverter.Create(keys);
            if (options.ApiKey is { Length: > 0 } apiKey)
            {
                client.ApiKey = apiKey;
                client.Tls = new TlsOptions();
            }
        });
        builder.Services.AddHealthChecks().AddCheck<TemporalReadinessCheck>("temporal", tags: [HealthTags.Ready]);

        // Deployment options go into AddHostedTemporalWorker, not ConfigureOptions: the task queue plus the version identify the worker.
        var deployment = new WorkerDeploymentOptions(new WorkerDeploymentVersion(deploymentName, buildId), useWorkerVersioning: true)
        {
            DefaultVersioningBehavior = VersioningBehavior.Pinned,
        };
        ITemporalWorkerServiceOptionsBuilder worker = builder.Services.AddHostedTemporalWorker(taskQueue, deployment);
        foreach (Type workflow in workflows) worker.AddWorkflow(workflow);
        return worker;
    }
}
