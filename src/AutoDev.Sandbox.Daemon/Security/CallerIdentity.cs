using System.Formats.Asn1;
using System.Security.Cryptography.X509Certificates;
using Grpc.Core;
using Microsoft.Extensions.Options;

namespace AutoDev.Sandbox.Daemon.Security;

/// <summary>Who is calling, from the mTLS client certificate.</summary>
public enum CallerRole
{
    Unknown,
    Runner,
    Controller,
}

/// <summary>
/// Classifies the caller by the URI SAN of its client certificate (spec Section 3.2 Z4: ingress only from the leasing
/// runner; Bind, Materialize, ApplyPatch and Restore only from the controller). In Local mode there is no mTLS, so every
/// caller counts as the controller and the per-run token is the only check.
/// </summary>
public sealed class CallerIdentity(IOptions<SandboxdOptions> options, SandboxdMode mode)
{
    private const string SubjectAltNameOid = "2.5.29.17";

    /// <summary>The caller's role; Kestrel has already validated the chain against the client CA.</summary>
    public CallerRole RoleOf(ServerCallContext context)
    {
        if (mode.IsLocal) return CallerRole.Controller;
        X509Certificate2? certificate = context.GetHttpContext().Connection.ClientCertificate;
        if (certificate is null) return CallerRole.Unknown;
        // VERIFY(spec §3.2): the workload identity format (SPIFFE-style URI SANs from the mesh or cert-manager CSI driver).
        IReadOnlyList<string> uris = UriSans(certificate);
        SandboxdTlsOptions tls = options.Value.Tls;
        if (uris.Any(u => tls.ControllerIdentities.Contains(u, StringComparer.Ordinal))) return CallerRole.Controller;
        if (uris.Any(u => tls.RunnerIdentities.Contains(u, StringComparer.Ordinal))) return CallerRole.Runner;
        return CallerRole.Unknown;
    }

    /// <summary>Throws PERMISSION_DENIED unless the caller is the controller.</summary>
    public void RequireController(ServerCallContext context)
    {
        if (RoleOf(context) != CallerRole.Controller) throw new RpcException(new Status(StatusCode.PermissionDenied, "Controller only"));
    }

    /// <summary>Throws PERMISSION_DENIED unless the caller is a runner or the controller.</summary>
    public void RequireKnown(ServerCallContext context)
    {
        if (RoleOf(context) == CallerRole.Unknown) throw new RpcException(new Status(StatusCode.PermissionDenied, "Unknown caller"));
    }

    /// <summary>The <c>uniformResourceIdentifier</c> entries of the subject alternative name extension.</summary>
    public static IReadOnlyList<string> UriSans(X509Certificate2 certificate)
    {
        var uris = new List<string>();
        foreach (X509Extension extension in certificate.Extensions)
        {
            if (extension.Oid?.Value != SubjectAltNameOid) continue;
            AsnReader names = new AsnReader(extension.RawData, AsnEncodingRules.DER).ReadSequence();
            var uriTag = new Asn1Tag(TagClass.ContextSpecific, 6);
            while (names.HasData)
            {
                if (names.PeekTag().HasSameClassAndValue(uriTag)) uris.Add(names.ReadCharacterString(UniversalTagNumber.IA5String, uriTag));
                else names.ReadEncodedValue();
            }
        }
        return uris;
    }
}
