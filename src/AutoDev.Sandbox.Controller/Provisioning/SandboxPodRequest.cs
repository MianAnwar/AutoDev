using AutoDev.Contracts.Model;

namespace AutoDev.Sandbox.Controller.Provisioning;

/// <summary>What to create: one single-use sandbox for one run attempt.</summary>
/// <param name="MirrorEgress">True while the controller restores packages; removed before the agent's first turn.</param>
public sealed record SandboxPodRequest(
    string SandboxId,
    string Tenant,
    string CaseId,
    string RunId,
    int Attempt,
    SandboxMode Mode,
    DateTimeOffset ExpiresAt,
    bool MirrorEgress);
