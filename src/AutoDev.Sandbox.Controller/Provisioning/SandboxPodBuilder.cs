using k8s.Models;

namespace AutoDev.Sandbox.Controller.Provisioning;

/// <summary>
/// Builds the sandbox pod (spec Sections 3.1, 3.2 Z4, 9.1 and 10.1). A template may supply scheduling details, but the
/// isolation settings are always forced here, whatever the template says:
/// <list type="bullet">
/// <item>the Kata RuntimeClass (VM isolation with a guest kernel);</item>
/// <item>no service-account token, no service-link environment, no host network, PID or IPC;</item>
/// <item>non-root, read-only root filesystem (writable only: workspace, inbox, packages, scratch), no privilege
/// escalation, all capabilities dropped, RuntimeDefault seccomp;</item>
/// <item>resource limits, <c>activeDeadlineSeconds</c> = TTL, labels with the case and run IDs and a TTL annotation;</item>
/// <item>DNS limited by Cilium to the mirror name, or no DNS at all (<c>hostAliases</c> plus the mirror's private IP).</item>
/// </list>
/// The pod starts with the mirror-egress label for the controller's restore; the controller flips it to deny-all.
/// </summary>
public static class SandboxPodBuilder
{
    /// <summary>The container name.</summary>
    public const string ContainerName = "sandboxd";

    /// <summary>Non-root user and group of the image.</summary>
    public const long SandboxUser = 10001;

    /// <summary>Mount paths of the writable volumes and the TLS material.</summary>
    public const string WorkspacePath = "/workspace", InboxPath = "/sandbox/inbox", PackagesPath = "/sandbox/nuget", ScratchPath = "/tmp", TlsPath = "/etc/sandboxd/tls", NuGetConfigPath = "/etc/sandboxd/nuget";

    /// <summary>Builds the pod for <paramref name="request"/> from an optional template.</summary>
    public static V1Pod Build(SandboxPodRequest request, SandboxOptions options, string imageDigest, DateTimeOffset now, V1Pod? template = null)
    {
        V1Pod pod = template ?? new V1Pod();
        pod.ApiVersion = "v1";
        pod.Kind = "Pod";
        pod.Metadata = Metadata(request, options, imageDigest, pod.Metadata);
        V1PodSpec spec = pod.Spec ??= new V1PodSpec();
        long ttl = Math.Max(60, (long)(request.ExpiresAt - now).TotalSeconds);

        spec.RuntimeClassName = options.RuntimeClassName;
        spec.ServiceAccountName = options.ServiceAccountName;
        spec.AutomountServiceAccountToken = false;
        spec.EnableServiceLinks = false;
        spec.HostNetwork = false;
        spec.HostPID = false;
        spec.HostIPC = false;
        spec.ShareProcessNamespace = false;
        spec.RestartPolicy = "Never";
        spec.ActiveDeadlineSeconds = ttl;
        spec.TerminationGracePeriodSeconds = 5;
        spec.NodeSelector = new Dictionary<string, string>(spec.NodeSelector ?? new Dictionary<string, string>());
        foreach ((string key, string value) in options.NodeSelector) spec.NodeSelector[key] = value;
        spec.Tolerations = [.. spec.Tolerations ?? [], new V1Toleration { Key = "autodev.io/sandbox", OperatorProperty = "Exists", Effect = "NoSchedule" }];
        spec.SecurityContext = new V1PodSecurityContext
        {
            RunAsNonRoot = true,
            RunAsUser = SandboxUser,
            RunAsGroup = SandboxUser,
            FsGroup = SandboxUser,
            SeccompProfile = new V1SeccompProfile { Type = "RuntimeDefault" },
        };
        ApplyDns(spec, options);
        spec.Volumes = Volumes(options);
        spec.InitContainers = null;
        spec.EphemeralContainers = null;
        spec.Containers = [Container(options, imageDigest, spec.Containers?.FirstOrDefault()?.Resources)];
        return pod;
    }

    private static V1ObjectMeta Metadata(SandboxPodRequest request, SandboxOptions options, string imageDigest, V1ObjectMeta? template)
    {
        var labels = new Dictionary<string, string>(template?.Labels ?? new Dictionary<string, string>())
        {
            [SandboxLabels.AppName] = SandboxLabels.AppNameValue,
            [SandboxLabels.Tenant] = SandboxLabels.RequireValue(request.Tenant, nameof(request.Tenant)),
            [SandboxLabels.CaseId] = SandboxLabels.RequireValue(request.CaseId, nameof(request.CaseId)),
            [SandboxLabels.RunId] = SandboxLabels.RequireValue(request.RunId, nameof(request.RunId)),
            [SandboxLabels.Attempt] = request.Attempt.ToString(System.Globalization.CultureInfo.InvariantCulture),
            [SandboxLabels.Mode] = SandboxLabels.ModeValue(request.Mode),
            [SandboxLabels.Runner] = SandboxLabels.RunnerValue(request.Mode),
            [SandboxLabels.Egress] = request.MirrorEgress ? SandboxLabels.EgressMirror : SandboxLabels.EgressNone,
            [SandboxLabels.State] = SandboxLabels.StatePreparing,
        };
        var annotations = new Dictionary<string, string>(template?.Annotations ?? new Dictionary<string, string>())
        {
            [SandboxLabels.ExpiresAt] = SandboxLabels.FormatTime(request.ExpiresAt),
            [SandboxLabels.TtlSeconds] = ((long)options.MaxLifetime.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture),
            [SandboxLabels.ImageDigest] = imageDigest,
        };
        return new V1ObjectMeta { Name = request.SandboxId, NamespaceProperty = options.Namespace, Labels = labels, Annotations = annotations };
    }

    private static void ApplyDns(V1PodSpec spec, SandboxOptions options)
    {
        if (options.MirrorHostname is null || options.MirrorIp is null)
        {
            // Cilium's L7 DNS proxy answers only the mirror name (deploy/sandbox/cilium-mirror-egress.yaml).
            spec.DnsPolicy = "ClusterFirst";
            spec.DnsConfig = null;
            spec.HostAliases = null;
            return;
        }
        // No DNS at all: nothing listens on the loopback resolver, and the mirror resolves through /etc/hosts.
        spec.DnsPolicy = "None";
        spec.DnsConfig = new V1PodDNSConfig { Nameservers = ["127.0.0.1"] };
        spec.HostAliases = [new V1HostAlias { Ip = options.MirrorIp, Hostnames = [options.MirrorHostname] }];
    }

    private static List<V1Volume> Volumes(SandboxOptions options)
    {
        List<V1Volume> volumes =
        [
            EmptyDir("workspace", "16Gi"),
            EmptyDir("inbox", "2Gi"),
            EmptyDir("packages", "8Gi"),
            EmptyDir("scratch", "4Gi"),
        ];
        // VERIFY(spec §3.2): the cert-manager CSI driver attributes for per-pod server certificates (URI SAN, lifetime > 2 h).
        if (options.TlsCsiAttributes.Count > 0)
            volumes.Add(new V1Volume
            {
                Name = "tls",
                Csi = new V1CSIVolumeSource { Driver = "csi.cert-manager.io", ReadOnlyProperty = true, VolumeAttributes = new Dictionary<string, string>(options.TlsCsiAttributes) },
            });
        if (options.NuGetConfigMap is not null)
            volumes.Add(new V1Volume { Name = "nuget-config", ConfigMap = new V1ConfigMapVolumeSource { Name = options.NuGetConfigMap } });
        return volumes;
    }

    private static V1Volume EmptyDir(string name, string size) =>
        new() { Name = name, EmptyDir = new V1EmptyDirVolumeSource { SizeLimit = new ResourceQuantity(size) } };

    private static V1Container Container(SandboxOptions options, string imageDigest, V1ResourceRequirements? templateResources)
    {
        var resources = new Dictionary<string, ResourceQuantity>
        {
            ["cpu"] = new(options.Cpu),
            ["memory"] = new(options.Memory),
            ["ephemeral-storage"] = new(options.EphemeralStorage),
        };
        List<V1VolumeMount> mounts =
        [
            new() { Name = "workspace", MountPath = WorkspacePath },
            new() { Name = "inbox", MountPath = InboxPath },
            new() { Name = "packages", MountPath = PackagesPath },
            new() { Name = "scratch", MountPath = ScratchPath },
        ];
        if (options.TlsCsiAttributes.Count > 0) mounts.Add(new V1VolumeMount { Name = "tls", MountPath = TlsPath, ReadOnlyProperty = true });
        if (options.NuGetConfigMap is not null) mounts.Add(new V1VolumeMount { Name = "nuget-config", MountPath = NuGetConfigPath, ReadOnlyProperty = true });

        return new V1Container
        {
            Name = ContainerName,
            Image = imageDigest,
            ImagePullPolicy = "IfNotPresent",
            Ports = [new V1ContainerPort { Name = "grpc", ContainerPort = options.SandboxdPort, Protocol = "TCP" }],
            Env = Environment(options),
            // Limits equal requests (Guaranteed QoS); a template may only lower them, never remove them.
            Resources = new V1ResourceRequirements
            {
                Requests = templateResources?.Requests ?? resources,
                Limits = templateResources?.Limits ?? resources,
            },
            SecurityContext = new V1SecurityContext
            {
                RunAsNonRoot = true,
                RunAsUser = SandboxUser,
                RunAsGroup = SandboxUser,
                AllowPrivilegeEscalation = false,
                Privileged = false,
                ReadOnlyRootFilesystem = true,
                Capabilities = new V1Capabilities { Drop = ["ALL"] },
                SeccompProfile = new V1SeccompProfile { Type = "RuntimeDefault" },
            },
            VolumeMounts = mounts,
            // The gRPC port requires a client certificate, so kubelet probes the TCP socket only.
            ReadinessProbe = new V1Probe { TcpSocket = new V1TCPSocketAction { Port = options.SandboxdPort }, PeriodSeconds = 2, FailureThreshold = 60 },
        };
    }

    private static List<V1EnvVar> Environment(SandboxOptions options)
    {
        const string Prefix = "AutoDev__Sandboxd__";
        List<V1EnvVar> env =
        [
            new() { Name = "AutoDev__Mode", Value = "Production" },
            new() { Name = Prefix + "SandboxId", ValueFrom = new V1EnvVarSource { FieldRef = new V1ObjectFieldSelector { FieldPath = "metadata.name" } } },
            new() { Name = Prefix + "WorkspaceRoot", Value = WorkspacePath },
            new() { Name = Prefix + "InboxRoot", Value = InboxPath },
            new() { Name = Prefix + "ScratchRoot", Value = ScratchPath + "/sandboxd" },
            new() { Name = Prefix + "NuGetPackagesRoot", Value = PackagesPath },
            new() { Name = Prefix + "Port", Value = options.SandboxdPort.ToString(System.Globalization.CultureInfo.InvariantCulture) },
            new() { Name = Prefix + "Tls__CertificatePath", Value = TlsPath + "/tls.crt" },
            new() { Name = Prefix + "Tls__KeyPath", Value = TlsPath + "/tls.key" },
            new() { Name = Prefix + "Tls__ClientCaPath", Value = TlsPath + "/ca.crt" },
            new() { Name = "DOTNET_CLI_TELEMETRY_OPTOUT", Value = "1" },
        ];
        if (options.NuGetConfigMap is not null) env.Add(new V1EnvVar { Name = Prefix + "RestoreConfigFile", Value = NuGetConfigPath + "/NuGet.config" });
        if (options.MirrorProbe is not null) env.Add(new V1EnvVar { Name = Prefix + "EgressProbe", Value = options.MirrorProbe });
        for (int i = 0; i < options.ControllerIdentities.Count; i++)
            env.Add(new V1EnvVar { Name = $"{Prefix}Tls__ControllerIdentities__{i}", Value = options.ControllerIdentities[i] });
        for (int i = 0; i < options.RunnerIdentities.Count; i++)
            env.Add(new V1EnvVar { Name = $"{Prefix}Tls__RunnerIdentities__{i}", Value = options.RunnerIdentities[i] });
        return env;
    }
}
