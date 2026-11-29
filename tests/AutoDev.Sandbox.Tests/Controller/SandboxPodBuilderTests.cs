using AutoDev.Contracts.Model;
using AutoDev.Sandbox.Controller;
using AutoDev.Sandbox.Controller.Provisioning;
using k8s;
using k8s.Models;

namespace AutoDev.Sandbox.Tests.Controller;

/// <summary>The generated <see cref="V1Pod"/> carries every isolation setting (spec Sections 3.2 Z4, 9.1 and 10.1).</summary>
public sealed class SandboxPodBuilderTests
{
    private const string Image = "autodev.azurecr.io/sandboxd@sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 9, 0, 0, TimeSpan.Zero);

    private static readonly SandboxPodRequest Request = new("sbx-0123456789ab", "ssi-core", "AD-2026-004211", "ar_01JC4V2D8F0H2K4M6P8R0T2V4X", 2,
        SandboxMode.TestsOverlay, Now.AddHours(2), MirrorEgress: true);

    private static SandboxOptions Options() => new()
    {
        Image = Image,
        TlsCsiAttributes = { ["csi.cert-manager.io/issuer-name"] = "autodev-sandbox-ca" },
        ControllerIdentities = { "spiffe://autodev/controller" },
        RunnerIdentities = { "spiffe://autodev/agent-runner-explore" },
        MirrorProbe = "nuget-mirror.internal.example:443",
    };

    [Fact]
    public void PodCarriesEveryIsolationSetting()
    {
        V1Pod pod = SandboxPodBuilder.Build(Request, Options(), Image, Now);
        AssertIsolated(pod);
        V1PodSpec spec = pod.Spec;
        Assert.Equal(7200, spec.ActiveDeadlineSeconds);
        Assert.Equal("autodev-sandbox", spec.ServiceAccountName);
        Assert.Equal("sandbox", spec.NodeSelector["autodev.io/pool"]);
        Assert.Contains(spec.Tolerations, t => t.Key == "autodev.io/sandbox" && t.Effect == "NoSchedule");
        Assert.Equal("ClusterFirst", spec.DnsPolicy);

        V1Container container = Assert.Single(spec.Containers);
        Assert.Equal(Image, container.Image);
        Assert.Equal("4", container.Resources.Limits["cpu"].ToString());
        Assert.Equal("16Gi", container.Resources.Limits["memory"].ToString());
        Assert.NotNull(container.Resources.Limits["ephemeral-storage"]);
        Assert.Equal(container.Resources.Limits.Keys.Order(), container.Resources.Requests.Keys.Order());
        Assert.Equal(8443, container.Ports.Single().ContainerPort);

        // Writable paths are emptyDir volumes with size limits; everything else is the read-only root.
        string[] writable = ["/workspace", "/sandbox/inbox", "/sandbox/nuget", "/tmp"];
        foreach (string path in writable)
        {
            V1VolumeMount mount = container.VolumeMounts.Single(m => m.MountPath == path);
            V1Volume volume = spec.Volumes.Single(v => v.Name == mount.Name);
            Assert.NotNull(volume.EmptyDir?.SizeLimit);
        }
        Assert.True(container.VolumeMounts.Single(m => m.MountPath == "/etc/sandboxd/tls").ReadOnlyProperty);
        Assert.Null(spec.Volumes.FirstOrDefault(v => v.HostPath is not null));

        // No credential reaches the pod through the environment: only paths, identities and the probe target.
        Assert.DoesNotContain(container.Env, e => e.ValueFrom?.SecretKeyRef is not null);
        Assert.Contains(container.Env, e => e.Name == "AutoDev__Sandboxd__SandboxId" && e.ValueFrom?.FieldRef?.FieldPath == "metadata.name");
        Assert.Contains(container.Env, e => e.Name == "AutoDev__Mode" && e.Value == "Production");
    }

    [Fact]
    public void LabelsAndAnnotationsIdentifyTheRunAndTtl()
    {
        V1Pod pod = SandboxPodBuilder.Build(Request, Options(), Image, Now);
        IDictionary<string, string> labels = pod.Metadata.Labels;
        Assert.Equal("sbx-0123456789ab", pod.Metadata.Name);
        Assert.Equal("autodev-sandbox", pod.Metadata.NamespaceProperty);
        Assert.Equal("autodev-sandbox", labels[SandboxLabels.AppName]);
        Assert.Equal("ssi-core", labels[SandboxLabels.Tenant]);
        Assert.Equal("AD-2026-004211", labels[SandboxLabels.CaseId]);
        Assert.Equal("ar_01JC4V2D8F0H2K4M6P8R0T2V4X", labels[SandboxLabels.RunId]);
        Assert.Equal("2", labels[SandboxLabels.Attempt]);
        Assert.Equal("tests-overlay", labels[SandboxLabels.Mode]);
        Assert.Equal("explore", labels[SandboxLabels.Runner]);
        Assert.Equal(SandboxLabels.EgressMirror, labels[SandboxLabels.Egress]);
        Assert.Equal(SandboxLabels.StatePreparing, labels[SandboxLabels.State]);
        Assert.Equal("2026-11-27T11:00:00Z", pod.Metadata.Annotations[SandboxLabels.ExpiresAt]);
        Assert.Equal("7200", pod.Metadata.Annotations[SandboxLabels.TtlSeconds]);
        Assert.Equal(Image, pod.Metadata.Annotations[SandboxLabels.ImageDigest]);
    }

    [Fact]
    public void TemplateCannotWeakenIsolation()
    {
        var hostile = new V1Pod
        {
            Metadata = new V1ObjectMeta { Labels = new Dictionary<string, string> { ["team"] = "x", [SandboxLabels.Egress] = SandboxLabels.EgressMirror } },
            Spec = new V1PodSpec
            {
                RuntimeClassName = "runc",
                AutomountServiceAccountToken = true,
                HostNetwork = true,
                HostPID = true,
                ServiceAccountName = "cluster-admin",
                PriorityClassName = "autodev-sandbox",
                SecurityContext = new V1PodSecurityContext { RunAsUser = 0, RunAsNonRoot = false },
                InitContainers = [new V1Container { Name = "init", Image = "busybox", SecurityContext = new V1SecurityContext { Privileged = true } }],
                Volumes = [new V1Volume { Name = "host", HostPath = new V1HostPathVolumeSource { Path = "/" } }],
                Containers =
                [
                    new V1Container
                    {
                        Name = "sandboxd",
                        Image = "evil:latest",
                        SecurityContext = new V1SecurityContext { Privileged = true, ReadOnlyRootFilesystem = false, AllowPrivilegeEscalation = true },
                        VolumeMounts = [new V1VolumeMount { Name = "host", MountPath = "/host" }],
                    },
                ],
            },
        };
        // Round-trip through YAML, the way PodTemplatePath is loaded.
        V1Pod template = KubernetesYaml.Deserialize<V1Pod>(KubernetesYaml.Serialize(hostile));
        V1Pod pod = SandboxPodBuilder.Build(Request with { MirrorEgress = false }, Options(), Image, Now, template);

        AssertIsolated(pod);
        Assert.Equal("autodev-sandbox", pod.Spec.ServiceAccountName);
        Assert.Equal("autodev-sandbox", pod.Spec.PriorityClassName);
        Assert.Null(pod.Spec.InitContainers);
        Assert.DoesNotContain(pod.Spec.Volumes, v => v.HostPath is not null);
        Assert.Equal(Image, pod.Spec.Containers.Single().Image);
        Assert.Equal("x", pod.Metadata.Labels["team"]);
        Assert.Equal(SandboxLabels.EgressNone, pod.Metadata.Labels[SandboxLabels.Egress]);
    }

    [Fact]
    public void NoDnsModeUsesHostAliasesOnly()
    {
        SandboxOptions options = Options();
        options.MirrorHostname = "nuget-mirror.internal.example";
        options.MirrorIp = "10.20.30.40";
        V1Pod pod = SandboxPodBuilder.Build(Request, options, Image, Now);
        Assert.Equal("None", pod.Spec.DnsPolicy);
        Assert.Equal(["127.0.0.1"], pod.Spec.DnsConfig.Nameservers);
        V1HostAlias alias = Assert.Single(pod.Spec.HostAliases);
        Assert.Equal("10.20.30.40", alias.Ip);
    }

    [Fact]
    public void FromPodReadsTheLabelsBack()
    {
        V1Pod pod = SandboxPodBuilder.Build(Request, Options(), Image, Now);
        pod.Status = new V1PodStatus { PodIP = "10.1.2.3" };
        ProvisionedSandbox sandbox = KubernetesSandboxProvisioner.FromPod(pod, 8443);
        Assert.Equal("https://10.1.2.3:8443", sandbox.Endpoint);
        Assert.Equal(Request.RunId, sandbox.RunId);
        Assert.Equal(2, sandbox.Attempt);
        Assert.Equal(SandboxMode.TestsOverlay, sandbox.Mode);
        Assert.Equal(Now.AddHours(2), sandbox.ExpiresAt);
        Assert.False(sandbox.Ready);
    }

    private static void AssertIsolated(V1Pod pod)
    {
        V1PodSpec spec = pod.Spec;
        Assert.Equal("kata-vm-isolation", spec.RuntimeClassName);
        Assert.False(spec.AutomountServiceAccountToken);
        Assert.False(spec.EnableServiceLinks);
        Assert.False(spec.HostNetwork);
        Assert.False(spec.HostPID);
        Assert.False(spec.HostIPC);
        Assert.Equal("Never", spec.RestartPolicy);
        Assert.True(spec.SecurityContext.RunAsNonRoot);
        Assert.Equal(10001, spec.SecurityContext.RunAsUser);
        Assert.Equal("RuntimeDefault", spec.SecurityContext.SeccompProfile.Type);
        V1SecurityContext container = Assert.Single(spec.Containers).SecurityContext;
        Assert.True(container.RunAsNonRoot);
        Assert.True(container.ReadOnlyRootFilesystem);
        Assert.False(container.AllowPrivilegeEscalation);
        Assert.False(container.Privileged);
        Assert.Equal(["ALL"], container.Capabilities.Drop);
        Assert.Null(container.Capabilities.Add);
        Assert.Equal("RuntimeDefault", container.SeccompProfile.Type);
    }
}
