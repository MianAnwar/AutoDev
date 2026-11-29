namespace AutoDev.Sandbox.Controller.Provisioning;

/// <summary>The folders of one local sandbox.</summary>
public sealed record LocalSandboxdSpec(string SandboxId, string WorkspaceRoot, string InboxRoot, string ScratchRoot);
