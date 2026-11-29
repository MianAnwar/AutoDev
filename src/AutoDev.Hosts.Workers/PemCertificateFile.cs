using System.Security.Cryptography.X509Certificates;

namespace AutoDev.Hosts.Workers;

/// <summary>
/// A server certificate read from PEM files and re-read when the certificate file changes, so a short-lived workload
/// certificate rotated by the cert-manager CSI driver is picked up without a restart. A failed re-read keeps the previous
/// certificate until the next handshake.
/// </summary>
public sealed class PemCertificateFile(string certificatePath, string keyPath)
{
    private readonly Lock _gate = new();
    private X509Certificate2 _current = X509Certificate2.CreateFromPemFile(certificatePath, keyPath);
    private DateTime _loadedFrom = File.GetLastWriteTimeUtc(certificatePath);

    /// <summary>The certificate as of the file's last write.</summary>
    public X509Certificate2 Current
    {
        get
        {
            DateTime written = File.GetLastWriteTimeUtc(certificatePath);
            if (written == _loadedFrom) return _current;
            lock (_gate)
            {
                if (written == _loadedFrom) return _current;
                try
                {
                    _current = X509Certificate2.CreateFromPemFile(certificatePath, keyPath);
                    _loadedFrom = written;
                }
                catch (Exception e) when (e is IOException or System.Security.Cryptography.CryptographicException)
                {
                    // The CSI driver writes the pair non-atomically; the next handshake retries.
                }
                return _current;
            }
        }
    }
}
