using AutoDev.Contracts.Catalog;
using Microsoft.Extensions.Options;
using Temporalio.Extensions.Hosting;

namespace AutoDev.Hosts.Workers;

/// <summary>
/// The DI smoke check behind <c>AutoDev.Hosts.Workers check</c>: without connecting to Temporal or starting hosted
/// services, it runs every <c>ValidateOnStart</c> validation, resolves each hosted role's activity interfaces in a scope,
/// and compares the activities registered on the role's worker with the catalog entries of those interfaces.
/// </summary>
public static class WorkerSmokeCheck
{
    /// <summary>The problems found in a built host; empty when every hosted role is wired.</summary>
    public static IReadOnlyList<string> Run(IServiceProvider services)
    {
        var failures = new List<string>(WorkerRoles.CatalogMismatches());
        try
        {
            services.GetService<IStartupValidator>()?.Validate();
        }
        catch (Exception e) when (e is OptionsValidationException or AggregateException)
        {
            failures.AddRange(Flatten(e));
        }

        var workers = services.GetRequiredService<IOptionsMonitor<TemporalWorkerServiceOptions>>();
        using IServiceScope scope = services.CreateScope();
        foreach (HostedRole hosted in services.GetServices<HostedRole>())
        {
            WorkerRole role = hosted.Role;
            foreach (Type type in role.ActivityInterfaces)
            {
                try
                {
                    scope.ServiceProvider.GetRequiredService(type);
                }
                catch (Exception e)
                {
                    failures.Add($"{role.Name}: {type.Name} does not resolve ({e.GetType().Name}: {e.Message})");
                }
            }

            TemporalWorkerServiceOptions options = workers.Get(hosted.WorkerOptionsName);
            var registered = options.Activities.Select(a => a.Name ?? "(dynamic)").ToHashSet(StringComparer.Ordinal);
            var expected = ActivityCatalog.All.Where(a => role.ActivityInterfaces.Contains(a.Interface)).Select(a => a.Name).ToHashSet(StringComparer.Ordinal);
            if (options.TaskQueue != role.TaskQueue) failures.Add($"{role.Name}: worker polls {options.TaskQueue}, not {role.TaskQueue}");
            if (options.Workflows.Count > 0) failures.Add($"{role.Name}: an activity worker registers {options.Workflows.Count} workflows");
            foreach (string missing in expected.Except(registered).Order(StringComparer.Ordinal)) failures.Add($"{role.Name}: {missing} is not registered");
            foreach (string extra in registered.Except(expected).Order(StringComparer.Ordinal)) failures.Add($"{role.Name}: {extra} is registered but not in its catalog interfaces");
        }
        return failures;
    }

    /// <summary>Runs the check on <paramref name="app"/>, writes a metadata-only report, and returns the process exit code.</summary>
    public static int Report(IHost app, TextWriter output)
    {
        IReadOnlyList<string> failures = Run(app.Services);
        var workers = app.Services.GetRequiredService<IOptionsMonitor<TemporalWorkerServiceOptions>>();
        foreach (HostedRole hosted in app.Services.GetServices<HostedRole>())
        {
            TemporalWorkerServiceOptions options = workers.Get(hosted.WorkerOptionsName);
            output.WriteLine($"role {hosted.Role.Name}: queue {options.TaskQueue}, deployment {options.DeploymentOptions?.Version?.ToCanonicalString()}, "
                + $"{options.Activities.Count} activities, max concurrent {options.MaxConcurrentActivities?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "SDK default"}");
        }
        foreach (string failure in failures) output.WriteLine($"FAIL {failure}");
        output.WriteLine(failures.Count == 0 ? "check passed" : $"check failed: {failures.Count} problem(s)");
        return failures.Count == 0 ? 0 : 1;
    }

    private static IEnumerable<string> Flatten(Exception e) => e switch
    {
        OptionsValidationException options => options.Failures,
        AggregateException aggregate => aggregate.InnerExceptions.SelectMany(Flatten),
        _ => [$"{e.GetType().Name}: {e.Message}"],
    };
}
