namespace AutoDev.Hosts.Workers;

/// <summary>A role running in this process, with the options name of its hosted Temporal worker.</summary>
/// <param name="Role">The role.</param>
/// <param name="WorkerOptionsName">The named <c>TemporalWorkerServiceOptions</c> of the role's worker.</param>
public sealed record HostedRole(WorkerRole Role, string WorkerOptionsName);
