using Aspire.Hosting.ApplicationModel;
using TemporalCommunity.Aspire.Hosting;

namespace AutoDev.AppHost;

/// <summary>Environment wiring shared by the AutoDev processes of a Local run (configuration keys as the libraries bind them).</summary>
public static class AutoDevResourceExtensions
{
    /// <summary>The tenant of the Local run, as in the samples and tests.</summary>
    public const string Tenant = "ssi-core";

    /// <summary>Local mode, the Development environment, the tenant, the Local build ID and the health endpoints.</summary>
    public static IResourceBuilder<ProjectResource> WithLocalMode(this IResourceBuilder<ProjectResource> project, bool http = true)
    {
        project.WithEnvironment("DOTNET_ENVIRONMENT", "Development")
            .WithEnvironment("AutoDev__Mode", "Local")
            .WithEnvironment("AutoDev__Tenant", Tenant)
            .WithEnvironment("AutoDev__Environment", "local")
            .WithEnvironment("BUILD_ID", WorkerVersions.LocalBuildId);
        return http ? project.WithHttpEndpoint().WithHttpHealthCheck("/healthz") : project;
    }

    /// <summary>
    /// The dev server and the run's payload key. Both key shapes of <c>AutoDev:Temporal</c> are set: the workflow and activity
    /// hosts read <c>Host</c> and <c>PayloadKeyId</c>, the edge services <c>Address</c> and <c>CurrentPayloadKeyId</c>.
    /// </summary>
    public static IResourceBuilder<ProjectResource> WithTemporal(this IResourceBuilder<ProjectResource> project,
        IResourceBuilder<TemporalContainerResource> temporal, LocalRunSecrets run)
    {
        EndpointReferenceExpression address = temporal.Resource.PrimaryEndpoint.Property(EndpointProperty.HostAndPort);
        return project.WithEnvironment("AutoDev__Temporal__Host", $"{address}")
            .WithEnvironment("AutoDev__Temporal__Address", $"{address}")
            .WithEnvironment("AutoDev__Temporal__Namespace", temporal.Resource.Options.Namespace)
            .WithEnvironment("AutoDev__Temporal__PayloadKeyId", LocalRunSecrets.PayloadKeyId)
            .WithEnvironment("AutoDev__Temporal__CurrentPayloadKeyId", LocalRunSecrets.PayloadKeyId)
            .WithEnvironment($"AutoDev__Temporal__PayloadKeys__{LocalRunSecrets.PayloadKeyId}", run.PayloadKey)
            .WaitFor(temporal);
    }

    /// <summary>
    /// The shared stores: PostgreSQL (migrated on start under an advisory lock) and a file-system artifact store for the run,
    /// so the processes see each other's inbox rows, ledger and artifacts.
    /// </summary>
    public static IResourceBuilder<ProjectResource> WithData(this IResourceBuilder<ProjectResource> project,
        IResourceBuilder<IResourceWithConnectionString> database, string artifactsRoot) =>
        project.WithEnvironment("AutoDev__Data__Store", "Postgres")
            .WithEnvironment("AutoDev__Data__ConnectionString", database)
            .WithEnvironment("AutoDev__Data__MigrateOnStart", "true")
            .WithEnvironment("AutoDev__Artifacts__Store", "FileSystem")
            .WithEnvironment("AutoDev__Artifacts__LocalRoot", artifactsRoot)
            .WithEnvironment("AutoDev__Artifacts__Environment", "local")
            .WaitFor(database);

    /// <summary>The private half of <paramref name="key"/> (<c>AutoDev:LocalKeys:{Purpose}</c>), for its one signing process.</summary>
    public static IResourceBuilder<ProjectResource> WithSigningKey(this IResourceBuilder<ProjectResource> project, LocalSigningKey key) =>
        project.WithEnvironment($"AutoDev__LocalKeys__{key.Purpose}__KeyId", key.KeyId)
            .WithEnvironment($"AutoDev__LocalKeys__{key.Purpose}__Pkcs8", key.Pkcs8);

    /// <summary>The public half of <paramref name="key"/> (<c>AutoDev:LocalKeys:{Purpose}</c>), for a verifier.</summary>
    public static IResourceBuilder<ProjectResource> WithPublicKey(this IResourceBuilder<ProjectResource> project, LocalSigningKey key) =>
        project.WithEnvironment($"AutoDev__LocalKeys__{key.Purpose}__KeyId", key.KeyId)
            .WithEnvironment($"AutoDev__LocalKeys__{key.Purpose}__PublicKeySpki", key.PublicKeySpki);

    /// <summary>
    /// The workflows' trusted keys for the integrations worker: <c>AutoDev:Control:TrustedKeys</c> (returned by
    /// <c>GetTrustedKeys</c>) and <c>AutoDev:Policy:TrustedKeys:{tenant}</c> (snapshotted into every gate), valid for a week.
    /// TODO(spec §4.6): G2's GetTrustedKeys could read <c>AutoDev:LocalKeys</c> directly (C15 worker side), making this mapping redundant.
    /// </summary>
    public static IResourceBuilder<ProjectResource> WithTrustedKeys(this IResourceBuilder<ProjectResource> project, LocalRunSecrets run)
    {
        string notBefore = run.StartedAt.AddHours(-1).ToString("O");
        string notAfter = run.StartedAt.AddDays(7).ToString("O");
        for (int i = 0; i < run.TrustedByWorkflows.Count; i++)
        {
            LocalSigningKey key = run.TrustedByWorkflows[i];
            foreach (string prefix in new[] { $"AutoDev__Control__TrustedKeys__{i}", $"AutoDev__Policy__TrustedKeys__{Tenant}__{i}" })
            {
                project.WithEnvironment($"{prefix}__KeyId", key.KeyId)
                    .WithEnvironment($"{prefix}__Purpose", key.Purpose)
                    .WithEnvironment($"{prefix}__PublicKeySpki", key.PublicKeySpki)
                    .WithEnvironment($"{prefix}__NotBefore", notBefore)
                    .WithEnvironment($"{prefix}__NotAfter", notAfter);
            }
        }
        return project;
    }

    /// <summary>The policy release and the Local CODEOWNERS and role directory.</summary>
    public static IResourceBuilder<ProjectResource> WithPolicy(this IResourceBuilder<ProjectResource> project, string configRoot) =>
        project.WithEnvironment("AutoDev__Policy__PolicyPath", Path.Combine(configRoot, "autodev-policy"))
            .WithEnvironment("AutoDev__Policy__LocalDirectoryPath", Path.Combine(configRoot, "local", "directory.yaml"));

    /// <summary>
    /// The config bundle and the Claude client: the scripted model by default; with a key in the AppHost's user-secrets, the
    /// official SDK through the run's <c>autodev-llm-gateway</c>, which alone holds the key (spec Section 3.1).
    /// </summary>
    public static IResourceBuilder<ProjectResource> WithLlm(this IResourceBuilder<ProjectResource> project, string configRoot,
        IResourceBuilder<ProjectResource> gateway, bool realClaude)
    {
        project.WithEnvironment("AutoDev__Llm__ConfigPath", Path.Combine(configRoot, "autodev-config"));
        if (!realClaude) return project.WithEnvironment("AutoDev__Llm__Client", "Scripted");
        return project.WithEnvironment("AutoDev__Llm__Client", "Anthropic")
            .WithEnvironment("AutoDev__Llm__GatewayUrl", gateway.GetEndpoint("http"))
            .WaitFor(gateway);
    }

    /// <summary>
    /// The Local sandbox controller: <c>sandboxd</c> started as a child process per sandbox, bundles and workspaces under the
    /// run folder, local repositories only, and the run's token key.
    /// </summary>
    public static IResourceBuilder<ProjectResource> WithLocalSandboxes(this IResourceBuilder<ProjectResource> project, LocalRunSecrets run,
        string sandboxdAssembly, string runRoot) =>
        project.WithEnvironment("AutoDev__Sandbox__Provisioner", "Local")
            .WithEnvironment("AutoDev__Sandbox__LocalLauncher", "Process")
            .WithEnvironment("AutoDev__Sandbox__SandboxdAssemblyPath", sandboxdAssembly)
            .WithEnvironment("AutoDev__Sandbox__RepoSource", "Local")
            .WithEnvironment("AutoDev__Sandbox__RunTokenKey", run.RunTokenKey)
            .WithEnvironment("AutoDev__Sandbox__BundleCacheRoot", Path.Combine(runRoot, "bundles"))
            .WithEnvironment("AutoDev__Sandbox__LocalRoot", Path.Combine(runRoot, "sandboxes"));
}
