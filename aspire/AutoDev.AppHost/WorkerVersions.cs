using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Temporalio.Api.WorkflowService.V1;
using Temporalio.Client;
using TemporalCommunity.Aspire.Hosting;

namespace AutoDev.AppHost;

/// <summary>
/// Every AutoDev worker polls with Worker Versioning (<c>WorkerDeploymentVersion(deployment, BUILD_ID)</c>, spec Section 4.8),
/// and the server routes tasks only to a deployment's current version. In production the rollout sets it (CI or the Temporal
/// Worker Controller, spec Section 10.1). Locally nothing would, so once the dev server is healthy the AppHost makes build
/// <see cref="LocalBuildId"/> current for every deployment of the run, before or after its workers first poll.
/// </summary>
public static class WorkerVersions
{
    /// <summary>The <c>BUILD_ID</c> of every Local process.</summary>
    public const string LocalBuildId = "local";

    /// <summary>Sets <see cref="LocalBuildId"/> current for <paramref name="deployments"/> when <paramref name="temporal"/> is ready.</summary>
    public static void PromoteWhenReady(IDistributedApplicationBuilder builder, IResourceBuilder<TemporalContainerResource> temporal, IReadOnlyList<string> deployments)
    {
        builder.Eventing.Subscribe<ResourceReadyEvent>(temporal.Resource, async (ready, cancellationToken) =>
        {
            ILogger logger = ready.Services.GetRequiredService<ResourceLoggerService>().GetLogger(ready.Resource);
            EndpointReference endpoint = temporal.Resource.PrimaryEndpoint;
            string ns = temporal.Resource.Options.Namespace;
            try
            {
                ITemporalClient client = await TemporalClient.ConnectAsync(new TemporalClientConnectOptions($"{endpoint.Host}:{endpoint.Port}") { Namespace = ns });
                foreach (string deployment in deployments)
                {
                    await client.WorkflowService.SetWorkerDeploymentCurrentVersionAsync(
                        new SetWorkerDeploymentCurrentVersionRequest
                        {
                            Namespace = ns,
                            DeploymentName = deployment,
                            BuildId = LocalBuildId,
                            AllowNoPollers = true,
                            Identity = "autodev-apphost",
                        },
                        new RpcOptions { CancellationToken = cancellationToken });
                }
                logger.LogInformation("Set build {BuildId} current for {Count} worker deployments", LocalBuildId, deployments.Count);
            }
            catch (Exception e) when (e is Temporalio.Exceptions.RpcException or InvalidOperationException)
            {
                logger.LogError("Could not set the Local worker versions current ({Error}); run: temporal worker deployment set-current-version --deployment-name <name> --build-id {BuildId} --allow-no-pollers",
                    e.GetType().Name, LocalBuildId);
            }
        });
    }
}
