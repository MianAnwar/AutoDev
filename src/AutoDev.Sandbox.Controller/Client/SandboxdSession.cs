using System.Diagnostics;
using AutoDev.Contracts.Security;
using AutoDev.Sandbox.Protocol;

namespace AutoDev.Sandbox.Controller.Client;

/// <summary>
/// A <c>sandboxd</c> client bound to one sandbox, run and attempt, with the derived run token. The token lives only in
/// memory; <see cref="RunTokenSha256"/> is what <c>Bind</c> hands to the pod.
/// </summary>
public sealed class SandboxdSession(Sandboxd.SandboxdClient client, string sandboxId, string runId, int attempt, string runToken)
{
    /// <summary>The gRPC client.</summary>
    public Sandboxd.SandboxdClient Client { get; } = client;

    /// <summary>The sandbox.</summary>
    public string SandboxId { get; } = sandboxId;

    /// <summary>The lowercase hex SHA-256 of the run token.</summary>
    public string RunTokenSha256 { get; } = SandboxRunTokens.Hash(runToken);

    /// <summary>The call context of every request after <c>Bind</c>.</summary>
    public CallContext Context() => new()
    {
        SandboxId = SandboxId,
        AgentRunId = runId,
        Attempt = attempt,
        RunToken = runToken,
        TraceParent = Activity.Current?.Id ?? "",
    };

    /// <summary>The call context of <c>Bind</c>: no token (the controller authenticates with its mTLS identity).</summary>
    public CallContext BindContext()
    {
        CallContext context = Context();
        context.RunToken = "";
        return context;
    }
}
