using AutoDev.Contracts.Temporal;
using AutoDev.Observability;
using AutoDev.Workflows.Hosting;
using Microsoft.Extensions.Options;
using Temporalio.Client;
using Temporalio.Common;
using Temporalio.Extensions.Hosting;
using Temporalio.Worker;

namespace AutoDev.Hosts.Workers;

/// <summary>
/// Temporal wiring of the activity workers (spec Sections 4.8 and 11.5). It reuses the workflow hosts' settings
/// (<see cref="TemporalHostOptions"/> from <c>AutoDev:Temporal</c>, <see cref="PayloadKeys"/>, <see cref="TemporalReadinessCheck"/>)
/// and the same data converter and tracing interceptor, but registers no workflows: activity-only workers set no
/// <c>DefaultVersioningBehavior</c>.
/// </summary>
public static class ActivityWorkerHosting
{
    /// <summary>
    /// Registers the process's one Temporal client (AES-GCM data converter, tracing interceptor, shared runtime) and its
    /// readiness check. Production requires the payload keys and fails start-up without the settings. Local mode without
    /// configured keys generates a throw-away key, which no other process can read, so a multi-process Local run passes one
    /// shared key to every host (the AppHost does).
    /// </summary>
    public static void AddTemporalClient(IHostApplicationBuilder builder, bool production)
    {
        builder.Services.AddSingleton<IValidateOptions<TemporalHostOptions>>(new TemporalHostOptionsValidator(production));
        builder.Services.AddOptions<TemporalHostOptions>().Bind(builder.Configuration.GetSection(TemporalHostOptions.Section)).ValidateOnStart();

        // Bound and validated eagerly too: the client options are built before the host validates options.
        TemporalHostOptions options = builder.Configuration.GetSection(TemporalHostOptions.Section).Get<TemporalHostOptions>() ?? new TemporalHostOptions();
        ValidateOptionsResult validation = new TemporalHostOptionsValidator(production).Validate(null, options);
        if (validation.Failed) throw new OptionsValidationException(TemporalHostOptions.Section, typeof(TemporalHostOptions), validation.Failures);
        using ILoggerFactory startupLogs = LoggerFactory.Create(logging => logging.AddConsole());
        PayloadKeyRing keys = PayloadKeys.Load(options, production, startupLogs.CreateLogger(typeof(ActivityWorkerHosting)));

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
    }

    /// <summary>
    /// Adds a hosted worker for <paramref name="role"/> in Worker Deployment <c>WorkerDeploymentVersion(role.Deployment,
    /// BUILD_ID)</c> with the role's activities, and records it as a <see cref="HostedRole"/> for the smoke check.
    /// <paramref name="slots"/> overrides the role's activity slots.
    /// </summary>
    public static void AddActivityWorker(IServiceCollection services, WorkerRole role, string buildId, int? slots)
    {
        // Deployment options go into AddHostedTemporalWorker, not ConfigureOptions: the task queue plus the version identify the worker.
        var deployment = new WorkerDeploymentOptions(new WorkerDeploymentVersion(role.Deployment, buildId), useWorkerVersioning: true);
        ITemporalWorkerServiceOptionsBuilder worker = services.AddHostedTemporalWorker(role.TaskQueue, deployment);
        if ((slots ?? role.Slots) is int max) worker.ConfigureOptions(o => o.MaxConcurrentActivities = max);
        role.RegisterActivities(worker);
        services.AddSingleton(new HostedRole(role, worker.ConfigureOptions().Name));
    }
}
