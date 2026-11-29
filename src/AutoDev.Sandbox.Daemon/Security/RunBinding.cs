using AutoDev.Contracts.Security;
using AutoDev.Sandbox.Protocol;

namespace AutoDev.Sandbox.Daemon.Security;

/// <summary>
/// What a call is authorized against: the run, attempt and workspace mode bound by the controller, and the PHI-fixture
/// deny-list (<c>denied_read_globs</c>; empty means none).
/// </summary>
public sealed record BoundRun(
    string AgentRunId, int Attempt, WorkspaceMode Mode, IReadOnlyList<string> WritableGlobs, DateTimeOffset ExpiresAt, IReadOnlyList<string> DeniedReadGlobs);

/// <summary>
/// The pod's binding to one run (spec Sections 3.1 and 5.4, <c>sandboxd.proto</c> header). The controller binds with only
/// the SHA-256 of the per-run token; every later call must carry the token, the bound <c>agent_run_id</c> and an attempt
/// no lower than the bound one. A higher attempt of the same run supersedes the older one, so a late attempt 1 can never
/// race attempt 2. Pods are single-use: a second run can never bind. A re-bind keeps every deny-list pattern already
/// bound (finding HYG-1), so it can never relax the PHI-fixture deny-list.
/// </summary>
public sealed class RunBinding(string sandboxId, TimeProvider time)
{
    /// <summary>Single-use pods live at most 2 h (spec Section 3.2 Z4).</summary>
    public static readonly TimeSpan MaxLifetime = TimeSpan.FromHours(2);

    private readonly Lock _gate = new();
    private string? _tokenHash;
    private BoundRun? _bound;

    /// <summary>The current binding, or null before the first <c>Bind</c>.</summary>
    public BoundRun? Current
    {
        get { lock (_gate) return _bound; }
    }

    /// <summary>Binds (or re-binds a higher attempt of the same run) and returns the bound attempt.</summary>
    public int Bind(BindRequest request)
    {
        CallContext context = request.Context ?? throw RpcErrors.Denied("Missing call context");
        RequireSandbox(context);
        if (string.IsNullOrEmpty(context.AgentRunId)) throw RpcErrors.Invalid("agent_run_id is required");
        if (context.Attempt < 1) throw RpcErrors.Invalid("attempt must be at least 1");
        if (!IsLowerHexSha256(request.RunTokenSha256)) throw RpcErrors.Invalid("run_token_sha256 must be lowercase hex SHA-256");
        if (request.Mode == WorkspaceMode.Unspecified) throw RpcErrors.Invalid("mode is required");
        IReadOnlyList<string> globs = request.WritableGlobs.ToList();
        foreach (string glob in globs)
            if (!Workspace.GlobMatcher.IsValidPattern(glob)) throw RpcErrors.Invalid("Invalid writable glob");
        if (request.DeniedReadGlobs.Count > Workspace.ReadDenyList.MaxPatterns || !request.DeniedReadGlobs.All(Workspace.ReadDenyList.IsValidPattern))
            throw RpcErrors.Invalid("Invalid denied_read_globs");
        IReadOnlyList<string> denied = request.DeniedReadGlobs.Distinct(StringComparer.Ordinal).ToList();

        DateTimeOffset now = time.GetUtcNow();
        DateTimeOffset cap = now + MaxLifetime;
        DateTimeOffset expires = request.ExpiresUnixSeconds > 0 ? DateTimeOffset.FromUnixTimeSeconds(request.ExpiresUnixSeconds) : cap;
        if (expires > cap) expires = cap;
        if (expires <= now) throw RpcErrors.Precondition("Binding already expired");

        lock (_gate)
        {
            if (_bound is { } bound)
            {
                if (!string.Equals(bound.AgentRunId, context.AgentRunId, StringComparison.Ordinal))
                    throw RpcErrors.Precondition("The sandbox is single-use and bound to another run");
                if (bound.Mode != request.Mode) throw RpcErrors.Precondition("The workspace mode cannot change");
                if (context.Attempt < bound.Attempt) throw RpcErrors.Precondition("Attempt superseded");
                if (context.Attempt == bound.Attempt)
                {
                    if (!string.Equals(_tokenHash, request.RunTokenSha256, StringComparison.Ordinal))
                        throw RpcErrors.Precondition("Attempt already bound");
                    return bound.Attempt;
                }
                // A higher attempt keeps the original expiry and deny-list: re-binding never extends the pod's life or
                // relaxes what it may read.
                expires = expires < bound.ExpiresAt ? expires : bound.ExpiresAt;
                denied = bound.DeniedReadGlobs.Union(denied, StringComparer.Ordinal).ToList();
            }

            _tokenHash = request.RunTokenSha256;
            _bound = new BoundRun(context.AgentRunId, context.Attempt, request.Mode, globs, expires, denied);
            return context.Attempt;
        }
    }

    /// <summary>
    /// Authorizes a call: FAILED_PRECONDITION for an older attempt, an unbound or expired pod; PERMISSION_DENIED for a
    /// wrong sandbox, run, unbound attempt or token. The token is compared with the bound hash in constant time.
    /// </summary>
    public BoundRun Authorize(CallContext? context)
    {
        if (context is null) throw RpcErrors.Denied("Missing call context");
        RequireSandbox(context);
        BoundRun bound;
        string tokenHash;
        lock (_gate)
        {
            bound = _bound ?? throw RpcErrors.Precondition("Sandbox not bound");
            tokenHash = _tokenHash!;
        }

        if (time.GetUtcNow() >= bound.ExpiresAt) throw RpcErrors.Precondition("Binding expired");
        if (!string.Equals(bound.AgentRunId, context.AgentRunId, StringComparison.Ordinal)) throw RpcErrors.Denied("Run not bound");
        if (context.Attempt < bound.Attempt) throw RpcErrors.Precondition("Attempt superseded");
        if (context.Attempt > bound.Attempt) throw RpcErrors.Denied("Attempt not bound");
        if (string.IsNullOrEmpty(context.RunToken) || !SandboxRunTokens.Matches(context.RunToken, tokenHash)) throw RpcErrors.Denied("Invalid run token");
        return bound;
    }

    private void RequireSandbox(CallContext context)
    {
        if (sandboxId.Length > 0 && !string.Equals(context.SandboxId, sandboxId, StringComparison.Ordinal))
            throw RpcErrors.Denied("Wrong sandbox");
    }

    private static bool IsLowerHexSha256(string value) =>
        value.Length == 64 && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}
