using System.Security.Cryptography;

namespace AutoDev.Contracts.Security;

/// <summary>Pure ES256 verification against a <see cref="TrustedKey"/>.</summary>
internal static class Es256
{
    public static bool Verify(TrustedKey key, ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature)
    {
        if (signature.Length != 64) return false;
        byte[] spki;
        try
        {
            spki = Convert.FromBase64String(key.PublicKeySpki);
        }
        catch (FormatException)
        {
            return false;
        }
        using ECDsa ecdsa = ECDsa.Create();
        try
        {
            ecdsa.ImportSubjectPublicKeyInfo(spki, out _);
        }
        catch (CryptographicException)
        {
            return false;
        }
        if (ecdsa.KeySize != 256) return false;
        return ecdsa.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    }
}
