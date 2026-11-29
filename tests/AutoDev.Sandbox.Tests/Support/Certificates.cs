using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace AutoDev.Sandbox.Tests.Support;

/// <summary>
/// Workload certificates generated per test (P-256, one hour): a CA, and leaves carrying a SPIFFE-style URI SAN and one
/// extended key usage. Never stored keys.
/// </summary>
public static class Certificates
{
    /// <summary>The TLS client authentication EKU.</summary>
    public const string ClientAuth = "1.3.6.1.5.5.7.3.2";

    /// <summary>The TLS server authentication EKU.</summary>
    public const string ServerAuth = "1.3.6.1.5.5.7.3.1";

    /// <summary>A self-signed CA (with its private key, so it can issue leaves).</summary>
    public static X509Certificate2 CreateCa(string name)
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(certificateAuthority: true, hasPathLengthConstraint: false, 0, critical: true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, critical: true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, critical: false));
        DateTimeOffset now = DateTimeOffset.UtcNow;
        return request.CreateSelfSigned(now.AddMinutes(-5), now.AddHours(1));
    }

    /// <summary>A leaf issued by <paramref name="ca"/> with the URI SAN <paramref name="uri"/> (plus a DNS name) and one EKU.</summary>
    public static X509Certificate2 CreateLeaf(X509Certificate2 ca, string uri, string extendedKeyUsage, string? extraUri = null)
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=autodev-workload", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("workload.autodev.svc");
        names.AddUri(new Uri(uri));
        if (extraUri is not null) names.AddUri(new Uri(extraUri));
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(certificateAuthority: false, hasPathLengthConstraint: false, 0, critical: true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(extendedKeyUsage)], critical: false));
        DateTimeOffset now = DateTimeOffset.UtcNow;
        return request.Create(ca, now.AddMinutes(-1), now.AddMinutes(30), RandomNumberGenerator.GetBytes(8));
    }
}
