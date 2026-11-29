using Temporalio.Extensions.Hosting;

namespace AutoDev.Hosts.Workers;

/// <summary>
/// One activity pool of <c>AutoDev.Hosts.Workers</c> (spec Sections 3.1, 10.1 and 11.1): the task queue it polls, its Worker
/// Deployment name (also its OpenTelemetry service name), the libraries it wires and the activity interfaces it hosts.
/// </summary>
/// <param name="Name">The value in <c>AutoDev:Worker:Roles</c>, for example <c>llm</c>.</param>
/// <param name="TaskQueue">The <c>TaskQueues</c> constant the role polls.</param>
/// <param name="Deployment">The Kubernetes deployment and Temporal Worker Deployment name (spec Section 10.1).</param>
/// <param name="Slots">Concurrent activities per pod (spec Section 10.1); null keeps the SDK default.</param>
/// <param name="Areas">The libraries the role's activities need.</param>
/// <param name="ActivityInterfaces">The contract interfaces the role hosts; the smoke check compares them with the catalog.</param>
/// <param name="RegisterActivities">The libraries' <c>AddAutoDev&lt;Area&gt;Activities()</c> calls for the role's worker.</param>
public sealed record WorkerRole(
    string Name,
    string TaskQueue,
    string Deployment,
    int? Slots,
    WorkerAreas Areas,
    IReadOnlyList<Type> ActivityInterfaces,
    Func<ITemporalWorkerServiceOptionsBuilder, ITemporalWorkerServiceOptionsBuilder> RegisterActivities);
