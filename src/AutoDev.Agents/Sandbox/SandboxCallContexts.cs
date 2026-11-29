using System.Diagnostics;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Security;
using AutoDev.Sandbox.Protocol;

namespace AutoDev.Agents.Sandbox;

/// <summary>
/// Builds the <see cref="CallContext"/> of every <c>sandboxd</c> call (spec Sections 3.1 and 5.4): sandbox, run,
/// activity attempt, the per-run token derived from the shared key (never in Temporal history, never logged) and the
/// W3C traceparent for the <c>autodev.sandbox.exec</c> span.
/// </summary>
public sealed class SandboxCallContexts(byte[] runTokenKey)
{
    /// <summary>The context for <paramref name="attempt"/> of <paramref name="agentRunId"/> in <paramref name="lease"/>.</summary>
    public CallContext For(SandboxLease lease, string agentRunId, int attempt) => new()
    {
        SandboxId = lease.SandboxId,
        AgentRunId = agentRunId,
        Attempt = attempt,
        RunToken = SandboxRunTokens.Derive(runTokenKey, lease.SandboxId, agentRunId, attempt),
        TraceParent = Activity.Current?.Id ?? "",
    };
}
