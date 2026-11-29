extern alias sandboxd;

using AutoDev.Contracts.Security;
using Grpc.Core;
using Microsoft.Extensions.Time.Testing;
using sandboxd::AutoDev.Sandbox.Daemon.Security;
using Proto = sandboxd::AutoDev.Sandbox.Protocol;

namespace AutoDev.Sandbox.Tests.Daemon;

/// <summary>Per-run token and attempt binding (spec Sections 3.1 and 5.4; <c>sandboxd.proto</c> header).</summary>
public sealed class RunBindingTests
{
    private const string SandboxId = "sbx-0123456789ab";
    private const string RunId = "ar_01JC4V2D8F0H2K4M6P8R0T2V4X";
    private static readonly byte[] Key = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 27, 9, 0, 0, TimeSpan.Zero));

    [Fact]
    public void BoundTokenIsAccepted()
    {
        RunBinding binding = Bound(1);
        BoundRun run = binding.Authorize(Context(1, Token(1)));
        Assert.Equal(1, run.Attempt);
        Assert.Equal(Proto.WorkspaceMode.TestsOverlay, run.Mode);
    }

    [Fact]
    public void WrongTokenIsPermissionDenied()
    {
        RunBinding binding = Bound(1);
        Assert.Equal(StatusCode.PermissionDenied, Assert.Throws<RpcException>(() => binding.Authorize(Context(1, "not-the-token"))).StatusCode);
        Assert.Equal(StatusCode.PermissionDenied, Assert.Throws<RpcException>(() => binding.Authorize(Context(1, ""))).StatusCode);
        // A token derived for another sandbox does not match either.
        string other = SandboxRunTokens.Derive(Key, "sbx-ffffffffffff", RunId, 1);
        Assert.Equal(StatusCode.PermissionDenied, Assert.Throws<RpcException>(() => binding.Authorize(Context(1, other))).StatusCode);
    }

    [Fact]
    public void StaleAttemptIsRejectedAfterAHigherAttemptBinds()
    {
        RunBinding binding = Bound(1);
        Assert.Equal(2, binding.Bind(BindRequest(2)));
        var stale = Assert.Throws<RpcException>(() => binding.Authorize(Context(1, Token(1))));
        Assert.Equal(StatusCode.FailedPrecondition, stale.StatusCode);
        Assert.Equal(2, binding.Authorize(Context(2, Token(2))).Attempt);
        // A late Bind for the old attempt cannot take the pod back.
        Assert.Equal(StatusCode.FailedPrecondition, Assert.Throws<RpcException>(() => binding.Bind(BindRequest(1))).StatusCode);
    }

    [Fact]
    public void UnboundAttemptIsDenied()
    {
        RunBinding binding = Bound(1);
        Assert.Equal(StatusCode.PermissionDenied, Assert.Throws<RpcException>(() => binding.Authorize(Context(2, Token(2)))).StatusCode);
    }

    [Fact]
    public void PodIsSingleUse()
    {
        RunBinding binding = Bound(1);
        Proto.BindRequest another = BindRequest(1);
        another.Context.AgentRunId = "ar_01JC4V2D8F0H2K4M6P8R0T2V4Y";
        Assert.Equal(StatusCode.FailedPrecondition, Assert.Throws<RpcException>(() => binding.Bind(another)).StatusCode);
    }

    [Fact]
    public void WrongSandboxAndUnboundPodAreRejected()
    {
        var binding = new RunBinding(SandboxId, _time);
        Assert.Equal(StatusCode.FailedPrecondition, Assert.Throws<RpcException>(() => binding.Authorize(Context(1, Token(1)))).StatusCode);
        binding.Bind(BindRequest(1));
        Proto.CallContext wrong = Context(1, Token(1));
        wrong.SandboxId = "sbx-other";
        Assert.Equal(StatusCode.PermissionDenied, Assert.Throws<RpcException>(() => binding.Authorize(wrong)).StatusCode);
    }

    [Fact]
    public void BindingExpiresAndIsCappedAtTwoHours()
    {
        RunBinding binding = new(SandboxId, _time);
        Proto.BindRequest request = BindRequest(1);
        request.ExpiresUnixSeconds = _time.GetUtcNow().AddHours(5).ToUnixTimeSeconds();
        binding.Bind(request);
        Assert.Equal(_time.GetUtcNow().AddHours(2), binding.Current!.ExpiresAt);
        _time.Advance(TimeSpan.FromHours(2));
        Assert.Equal(StatusCode.FailedPrecondition, Assert.Throws<RpcException>(() => binding.Authorize(Context(1, Token(1)))).StatusCode);
    }

    [Fact]
    public void TheDenyListIsValidatedAndARebindNeverRelaxesIt()
    {
        var binding = new RunBinding(SandboxId, _time);
        Proto.BindRequest invalid = BindRequest(1);
        invalid.DeniedReadGlobs.Add("../outside/**");
        Assert.Equal(StatusCode.InvalidArgument, Assert.Throws<RpcException>(() => binding.Bind(invalid)).StatusCode);
        Assert.Null(binding.Current);

        Proto.BindRequest first = BindRequest(1);
        first.DeniedReadGlobs.Add("**/fixtures/phi/**");
        binding.Bind(first);
        Assert.Equal(["**/fixtures/phi/**"], binding.Current!.DeniedReadGlobs);
        Proto.BindRequest second = BindRequest(2);
        second.DeniedReadGlobs.Add("**/*.phi.json");
        binding.Bind(second);
        Assert.Equal(["**/fixtures/phi/**", "**/*.phi.json"], binding.Current!.DeniedReadGlobs);
    }

    private RunBinding Bound(int attempt)
    {
        var binding = new RunBinding(SandboxId, _time);
        binding.Bind(BindRequest(attempt));
        return binding;
    }

    private static string Token(int attempt) => SandboxRunTokens.Derive(Key, SandboxId, RunId, attempt);

    private static Proto.BindRequest BindRequest(int attempt)
    {
        var request = new Proto.BindRequest
        {
            Context = new Proto.CallContext { SandboxId = SandboxId, AgentRunId = RunId, Attempt = attempt },
            RunTokenSha256 = SandboxRunTokens.Hash(Token(attempt)),
            Mode = Proto.WorkspaceMode.TestsOverlay,
        };
        request.WritableGlobs.Add("tests/**");
        return request;
    }

    private static Proto.CallContext Context(int attempt, string token) =>
        new() { SandboxId = SandboxId, AgentRunId = RunId, Attempt = attempt, RunToken = token };
}
