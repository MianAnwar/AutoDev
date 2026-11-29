using AutoDev.Contracts.Model;

namespace AutoDev.Sandbox.Controller.Provisioning;

/// <summary>A running sandbox and the labels it carries.</summary>
/// <param name="Endpoint">The <c>sandboxd</c> address (<c>https://</c> with mTLS; <c>http://</c> only in Local mode).</param>
/// <param name="Ready">The controller finished preparing it (bundle, bind, restore, egress lock).</param>
public sealed record ProvisionedSandbox(
    string SandboxId,
    string Endpoint,
    string ImageDigest,
    string Tenant,
    string CaseId,
    string RunId,
    int Attempt,
    SandboxMode Mode,
    DateTimeOffset ExpiresAt,
    bool Ready);
