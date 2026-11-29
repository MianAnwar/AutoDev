using Grpc.Core;

namespace AutoDev.Sandbox.Daemon;

/// <summary>
/// The gRPC statuses <c>sandboxd</c> returns. Messages carry the reason only, never file content or argv values, so the
/// harness can turn them into tool errors with guidance (spec Section 5.4 step 6).
/// </summary>
public static class RpcErrors
{
    /// <summary>The response trailer naming why a call was refused; its value is <see cref="PhiFixtureReason"/> for the deny-list.</summary>
    public const string DenyReasonTrailer = "autodev-deny-reason";

    /// <summary>The <see cref="DenyReasonTrailer"/> value of a PHI-fixture refusal.</summary>
    public const string PhiFixtureReason = "phi_fixture";

    /// <summary>The default PHI-fixture refusal, worded as guidance for the model.</summary>
    public const string PhiFixtureMessage =
        "The path is on the PHI-fixture deny-list: PHI fixtures cannot be read, listed, searched or written (spec Section 5.3). Use synthetic test data instead.";

    /// <summary>PERMISSION_DENIED: bad token, unbound attempt, path escape, protected path or a non-allowlisted command.</summary>
    public static RpcException Denied(string reason) => new(new Status(StatusCode.PermissionDenied, reason));

    /// <summary>
    /// PERMISSION_DENIED for the PHI-fixture deny-list (finding HYG-1), tagged with the <see cref="DenyReasonTrailer"/>
    /// trailer so <c>sandboxd</c> logs it as <c>sandbox.phi_fixture_denied</c>. <paramref name="reason"/> must name the deny-list.
    /// </summary>
    public static RpcException PhiFixture(string reason = PhiFixtureMessage) =>
        new(new Status(StatusCode.PermissionDenied, reason), new Metadata { { DenyReasonTrailer, PhiFixtureReason } });

    /// <summary>True for a refusal made by <see cref="PhiFixture"/>.</summary>
    public static bool IsPhiFixture(RpcException error) =>
        error.StatusCode == StatusCode.PermissionDenied && error.Trailers.GetValue(DenyReasonTrailer) == PhiFixtureReason;

    /// <summary>FAILED_PRECONDITION: superseded attempt, unbound or expired pod, wrong mode or missing workspace.</summary>
    public static RpcException Precondition(string reason) => new(new Status(StatusCode.FailedPrecondition, reason));

    /// <summary>INVALID_ARGUMENT: malformed request fields.</summary>
    public static RpcException Invalid(string reason) => new(new Status(StatusCode.InvalidArgument, reason));

    /// <summary>NOT_FOUND: the path or revision does not exist.</summary>
    public static RpcException NotFound(string reason) => new(new Status(StatusCode.NotFound, reason));

    /// <summary>INTERNAL: a sandbox-side failure (git or the file system); details stay in the pod.</summary>
    public static RpcException Internal(string reason) => new(new Status(StatusCode.Internal, reason));
}
