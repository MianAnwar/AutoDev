namespace AutoDev.Sandbox.Controller.Provisioning;

/// <summary>A label filter over sandboxes; null fields match everything.</summary>
public sealed record SandboxQuery(string? Tenant = null, string? CaseId = null, string? RunId = null)
{
    /// <summary>Every sandbox (the TTL reaper).</summary>
    public static readonly SandboxQuery All = new();

    /// <summary>True when <paramref name="sandbox"/> matches.</summary>
    public bool Matches(ProvisionedSandbox sandbox) =>
        (Tenant is null || Tenant == sandbox.Tenant) && (CaseId is null || CaseId == sandbox.CaseId) && (RunId is null || RunId == sandbox.RunId);
}
