using System.Globalization;
using System.Net;
using System.Text.Json;
using AutoDev.Contracts;
using k8s;
using k8s.Autorest;
using k8s.Models;
using Microsoft.Extensions.Options;
using Temporalio.Exceptions;

namespace AutoDev.Sandbox.Controller.Provisioning;

/// <summary>
/// Kata sandbox pods on AKS Pod Sandboxing (spec Sections 3.1 and 10.1). The pod comes from
/// <see cref="SandboxPodBuilder"/>; the bundle is streamed in over the exec API, so the pod never needs network access
/// to fetch it; egress is switched by the <c>autodev.io/egress</c> label that the deny-all and mirror policies select.
/// </summary>
public sealed class KubernetesSandboxProvisioner(IKubernetes client, IOptions<SandboxOptions> options, TimeProvider time) : ISandboxProvisioner
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
    private readonly SandboxOptions _options = options.Value;
    private readonly Lazy<V1Pod?> _template = new(() => LoadTemplate(options.Value.PodTemplatePath));

    /// <inheritdoc />
    public bool EnforcesEgress => true;

    /// <inheritdoc />
    public async Task<ProvisionedSandbox> CreateAsync(SandboxPodRequest request, CancellationToken cancellationToken)
    {
        string image = _options.Image ?? throw new InvalidOperationException("AutoDev:Sandbox:Image is not configured");
        if (!_options.ImageAllowlist.Contains(image, StringComparer.Ordinal))
            throw new ApplicationFailureException("The sandbox image is not allowlisted", errorType: ErrorTypes.ImageNotAllowlisted, nonRetryable: true);

        V1Pod pod = SandboxPodBuilder.Build(request, _options, image, time.GetUtcNow(), CloneTemplate());
        await client.CoreV1.CreateNamespacedPodAsync(pod, _options.Namespace, cancellationToken: cancellationToken);

        DateTimeOffset deadline = time.GetUtcNow() + _options.PodReadyTimeout;
        while (true)
        {
            V1Pod current = await client.CoreV1.ReadNamespacedPodAsync(request.SandboxId, _options.Namespace, cancellationToken: cancellationToken);
            if (current.Status?.Phase is "Failed" or "Succeeded") throw new InvalidOperationException("The sandbox pod terminated before it became ready");
            bool ready = current.Status?.Conditions?.Any(c => c.Type == "Ready" && c.Status == "True") == true;
            if (ready && current.Status?.PodIP is not null) return FromPod(current, _options.SandboxdPort);
            if (time.GetUtcNow() >= deadline) throw new TimeoutException("The sandbox pod did not become ready in time");
            await Task.Delay(PollInterval, time, cancellationToken);
        }
    }

    /// <inheritdoc />
    public async Task UploadBundleAsync(ProvisionedSandbox sandbox, string bundleRef, string bundlePath, CancellationToken cancellationToken)
    {
        long length = new FileInfo(bundlePath).Length;
        // dd stops after exactly `length` bytes, so the transfer never depends on stdin EOF over the exec websocket.
        // VERIFY(spec §3.1): pods/exec stdin streaming on KubernetesClient 21 (protocol v5); sandboxd re-checks the SHA-256.
        string[] command =
        [
            "dd", $"of={SandboxPodBuilder.InboxPath}/{bundleRef}", "bs=1M", "iflag=fullblock,count_bytes",
            $"count={length.ToString(CultureInfo.InvariantCulture)}", "status=none",
        ];
        int exitCode = await client.NamespacedPodExecAsync(sandbox.SandboxId, _options.Namespace, SandboxPodBuilder.ContainerName, command, false,
            async (stdin, _, _) =>
            {
                await using FileStream bundle = File.OpenRead(bundlePath);
                await bundle.CopyToAsync(stdin, cancellationToken);
                await stdin.FlushAsync(cancellationToken);
            },
            cancellationToken);
        if (exitCode != 0) throw new InvalidOperationException("Streaming the bundle into the sandbox failed");
    }

    /// <inheritdoc />
    public Task SetMirrorEgressAsync(ProvisionedSandbox sandbox, bool allowed, CancellationToken cancellationToken) =>
        PatchLabelAsync(sandbox.SandboxId, SandboxLabels.Egress, allowed ? SandboxLabels.EgressMirror : SandboxLabels.EgressNone, cancellationToken);

    /// <inheritdoc />
    public Task MarkReadyAsync(ProvisionedSandbox sandbox, CancellationToken cancellationToken) =>
        PatchLabelAsync(sandbox.SandboxId, SandboxLabels.State, SandboxLabels.StateReady, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<ProvisionedSandbox>> ListAsync(SandboxQuery query, CancellationToken cancellationToken)
    {
        var selector = new List<string> { $"{SandboxLabels.AppName}={SandboxLabels.AppNameValue}" };
        if (query.Tenant is not null) selector.Add($"{SandboxLabels.Tenant}={SandboxLabels.RequireValue(query.Tenant, nameof(query.Tenant))}");
        if (query.CaseId is not null) selector.Add($"{SandboxLabels.CaseId}={SandboxLabels.RequireValue(query.CaseId, nameof(query.CaseId))}");
        if (query.RunId is not null) selector.Add($"{SandboxLabels.RunId}={SandboxLabels.RequireValue(query.RunId, nameof(query.RunId))}");
        V1PodList pods = await client.CoreV1.ListNamespacedPodAsync(_options.Namespace, labelSelector: string.Join(',', selector), cancellationToken: cancellationToken);
        return pods.Items.Where(p => p.Metadata?.DeletionTimestamp is null).Select(p => FromPod(p, _options.SandboxdPort)).ToList();
    }

    /// <inheritdoc />
    public async Task DeleteAsync(string sandboxId, CancellationToken cancellationToken)
    {
        try
        {
            await client.CoreV1.DeleteNamespacedPodAsync(sandboxId, _options.Namespace, gracePeriodSeconds: 0, cancellationToken: cancellationToken);
        }
        catch (HttpOperationException e) when (e.Response.StatusCode == HttpStatusCode.NotFound)
        {
            // Already gone: releasing a destroyed pod is a no-op.
        }
    }

    /// <summary>Maps a pod back to its sandbox description from labels and annotations.</summary>
    public static ProvisionedSandbox FromPod(V1Pod pod, int port)
    {
        IDictionary<string, string> labels = pod.Metadata?.Labels ?? new Dictionary<string, string>();
        IDictionary<string, string> annotations = pod.Metadata?.Annotations ?? new Dictionary<string, string>();
        string ip = pod.Status?.PodIP ?? "";
        return new ProvisionedSandbox(
            SandboxId: pod.Metadata?.Name ?? "",
            Endpoint: ip.Length > 0 ? $"https://{ip}:{port.ToString(CultureInfo.InvariantCulture)}" : "",
            ImageDigest: annotations.TryGetValue(SandboxLabels.ImageDigest, out string? image) ? image : "",
            Tenant: labels.TryGetValue(SandboxLabels.Tenant, out string? tenant) ? tenant : "",
            CaseId: labels.TryGetValue(SandboxLabels.CaseId, out string? caseId) ? caseId : "",
            RunId: labels.TryGetValue(SandboxLabels.RunId, out string? runId) ? runId : "",
            Attempt: labels.TryGetValue(SandboxLabels.Attempt, out string? attempt) && int.TryParse(attempt, CultureInfo.InvariantCulture, out int n) ? n : 0,
            Mode: SandboxLabels.ParseMode(labels.TryGetValue(SandboxLabels.Mode, out string? mode) ? mode : null),
            // A pod without a readable expiry counts as expired, so the reaper never keeps it.
            ExpiresAt: SandboxLabels.ParseTime(annotations.TryGetValue(SandboxLabels.ExpiresAt, out string? expires) ? expires : null) ?? DateTimeOffset.MinValue,
            Ready: labels.TryGetValue(SandboxLabels.State, out string? state) && state == SandboxLabels.StateReady);
    }

    private Task PatchLabelAsync(string sandboxId, string label, string value, CancellationToken cancellationToken)
    {
        string body = JsonSerializer.Serialize(new { metadata = new { labels = new Dictionary<string, string> { [label] = value } } });
        return client.CoreV1.PatchNamespacedPodAsync(new V1Patch(body, V1Patch.PatchType.MergePatch), sandboxId, _options.Namespace, cancellationToken: cancellationToken);
    }

    // Each pod gets its own copy: the builder mutates the template object.
    private V1Pod? CloneTemplate() => _template.Value is { } template ? KubernetesJson.Deserialize<V1Pod>(KubernetesJson.Serialize(template)) : null;

    private static V1Pod? LoadTemplate(string? path) => path is null ? null : KubernetesYaml.Deserialize<V1Pod>(File.ReadAllText(path));
}
