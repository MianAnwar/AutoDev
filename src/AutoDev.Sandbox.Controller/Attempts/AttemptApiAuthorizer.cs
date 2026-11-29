using System.Formats.Asn1;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace AutoDev.Sandbox.Controller.Attempts;

/// <summary>
/// Who may call the internal attempt API (spec Sections 3.2 Z4 and 5.4): only the agent-runner. In Production the caller
/// presents an mTLS client certificate that chains to <see cref="SandboxOptions.RunnerCaPath"/> and carries one of
/// <see cref="SandboxOptions.AgentRunnerIdentities"/> as a URI SAN. The chain is checked here as well as by the host's TLS
/// settings. Local mode has no mTLS, so only loopback callers are admitted.
/// </summary>
public sealed class AttemptApiAuthorizer
{
    private const string SubjectAltNameOid = "2.5.29.17";
    private const string ClientAuthOid = "1.3.6.1.5.5.7.3.2";

    private readonly SandboxOptions _options;
    private readonly Lazy<X509Certificate2Collection> _runnerCa;

    /// <summary>Creates the authorizer; <paramref name="production"/> selects mTLS over the loopback rule.</summary>
    public AttemptApiAuthorizer(IOptions<SandboxOptions> options, bool production)
    {
        _options = options.Value;
        Production = production;
        _runnerCa = new Lazy<X509Certificate2Collection>(() =>
        {
            var ca = new X509Certificate2Collection();
            ca.ImportFromPemFile(_options.RunnerCaPath!);
            return ca;
        });
    }

    /// <summary>True when callers must present an agent-runner client certificate.</summary>
    public bool Production { get; }

    /// <summary>Fails start-up when Production lacks the agent-runner identities or their CA.</summary>
    public void EnsureConfigured()
    {
        if (!Production) return;
        if (_options.AgentRunnerIdentities.Count == 0 || _options.RunnerCaPath is null)
            throw new InvalidOperationException("AutoDev:Sandbox:AgentRunnerIdentities and RunnerCaPath are required to serve the attempt API in Production");
        _ = _runnerCa.Value;
    }

    /// <summary>True when the caller is the agent-runner.</summary>
    public async Task<bool> IsAgentRunnerAsync(HttpContext context, CancellationToken cancellationToken)
    {
        if (!Production) return context.Connection.RemoteIpAddress is { } address && IPAddress.IsLoopback(address);
        X509Certificate2? certificate = await context.Connection.GetClientCertificateAsync(cancellationToken);
        return certificate is not null
            && UriSans(certificate).Any(u => _options.AgentRunnerIdentities.Contains(u, StringComparer.Ordinal))
            && ChainsToRunnerCa(certificate);
    }

    /// <summary>The <c>uniformResourceIdentifier</c> entries of the subject alternative name extension.</summary>
    public static IReadOnlyList<string> UriSans(X509Certificate2 certificate)
    {
        var uris = new List<string>();
        var uriTag = new Asn1Tag(TagClass.ContextSpecific, 6);
        foreach (X509Extension extension in certificate.Extensions)
        {
            if (extension.Oid?.Value != SubjectAltNameOid) continue;
            AsnReader names = new AsnReader(extension.RawData, AsnEncodingRules.DER).ReadSequence();
            while (names.HasData)
            {
                if (names.PeekTag().HasSameClassAndValue(uriTag)) uris.Add(names.ReadCharacterString(UniversalTagNumber.IA5String, uriTag));
                else names.ReadEncodedValue();
            }
        }
        return uris;
    }

    private bool ChainsToRunnerCa(X509Certificate2 certificate)
    {
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.AddRange(_runnerCa.Value);
        chain.ChainPolicy.ApplicationPolicy.Add(new Oid(ClientAuthOid));
        // VERIFY(spec §3.2): revocation for short-lived workload certificates (none by default for the mesh CA).
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        return chain.Build(certificate);
    }
}
