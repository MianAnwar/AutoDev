using AutoDev.Contracts.Activities;
using AutoDev.Data.Artifacts;

namespace AutoDev.Agents.Sandbox;

/// <summary>
/// The in-process binder for <see cref="InMemorySandbox"/> (Local mode and tests). It applies the same rules as the
/// controller's <c>POST /internal/sandboxes/reacquire</c>: the request's own refusal, then the pod's binding check,
/// then a rebuild from the base files plus the checkpoint's <c>agent.workspace_patch</c>, bound to the new attempt.
/// </summary>
public sealed class InMemorySandboxBinder(InMemorySandbox sandbox, IArtifactStore artifacts) : ISandboxBinder
{
    /// <inheritdoc />
    public async Task<SandboxLease> BindAsync(SandboxReacquireRequest request, CancellationToken ct)
    {
        SandboxLease previous = request.PreviousLease;
        if (SandboxAttempts.IsBound(request))
        {
            // AcquireSandbox binds real pods; here the first attempt binds the in-memory pod itself.
            sandbox.Bind(previous.SandboxId, request.AgentRunId, request.NewAttempt);
            return previous;
        }
        SandboxAttempts.ThrowIfRefused(request.Refusal());
        byte[]? patch = request.PatchRef is { } patchRef ? await artifacts.GetContentAsync(patchRef, ct) : null;
        SandboxAttempts.ThrowIfRefused(sandbox.Rebuild(previous.SandboxId, request.AgentRunId, request.NewAttempt, patch));
        return SandboxAttempts.Verified(request, previous with { Attempt = request.NewAttempt });
    }
}
