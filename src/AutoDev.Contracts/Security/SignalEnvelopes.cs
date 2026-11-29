using System.Buffers.Text;
using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Security;

/// <summary>
/// Signs and verifies envelopes on state-changing signals and <c>RegisterMessage</c> (spec Sections 3.2 and 4.6): the
/// dispatcher signs webhook-derived messages, an integrations activity signs coordinator grants and losses, and the
/// kill-switch tooling signs <c>Pause</c>. Verification is pure; callers pass trusted keys and <c>Workflow.UtcNow</c>.
/// </summary>
public static class SignalEnvelopes
{
    private const string Domain = "autodev.envelope.v1";

    /// <summary>Tolerated clock skew on <c>IssuedAt</c>.</summary>
    public static readonly TimeSpan ClockSkew = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Maximum envelope lifetime. A signal is verified when the workflow task runs, which can be hours after delivery
    /// during a worker outage, so the window is wide; replaying a signed hint is harmless because webhooks are re-read
    /// with <c>FetchPrState</c> and lease tokens are re-checked before each push.
    /// </summary>
    public static readonly TimeSpan MaxLifetime = TimeSpan.FromHours(72);

    /// <summary>The exact bytes that are signed.</summary>
    public static byte[] SigningInput(ISignedMessage message, string keyId, DateTimeOffset issuedAt, DateTimeOffset expiresAt, string nonce) =>
        CanonicalEncoding.Encode(
            new string?[]
            {
                Domain, message.EnvelopeKind(), message.EnvelopeAudience(), keyId,
                CanonicalEncoding.Timestamp(issuedAt), CanonicalEncoding.Timestamp(expiresAt), nonce,
            }.Concat(message.CanonicalFields()));

    /// <summary>Signs <paramref name="message"/>; attach the result with <c>message with { Envelope = ... }</c>.</summary>
    public static async Task<SignedEnvelope> SignAsync(ISignedMessage message, ITokenSigner signer, DateTimeOffset now, TimeSpan lifetime,
        string nonce, CancellationToken cancellationToken = default)
    {
        if (signer.Purpose != message.EnvelopePurpose())
            throw new ArgumentException($"Key purpose {signer.Purpose} cannot sign {message.EnvelopeKind()}", nameof(signer));
        if (lifetime <= TimeSpan.Zero || lifetime > MaxLifetime) throw new ArgumentOutOfRangeException(nameof(lifetime));
        DateTimeOffset expires = now + lifetime;
        byte[] signature = await signer.SignAsync(SigningInput(message, signer.KeyId, now, expires, nonce), cancellationToken).ConfigureAwait(false);
        return new SignedEnvelope(signer.KeyId, now, expires, nonce, Base64Url.EncodeToString(signature));
    }

    /// <summary>Verifies the envelope of <paramref name="message"/> at <paramref name="now"/>.</summary>
    public static EnvelopeCheck Verify(ISignedMessage message, TrustedKeys keys, DateTimeOffset now)
    {
        if (message.Envelope is not { } envelope) return EnvelopeCheck.Missing;
        TrustedKey? key = keys.FindById(envelope.KeyId);
        if (key is null) return EnvelopeCheck.UnknownKey;
        if (key.Purpose != message.EnvelopePurpose()) return EnvelopeCheck.WrongPurpose;
        if (!key.IsValidAt(now)) return EnvelopeCheck.KeyNotValidAtTime;
        byte[] signature;
        try
        {
            signature = Base64Url.DecodeFromChars(envelope.Signature);
        }
        catch (FormatException)
        {
            return EnvelopeCheck.Malformed;
        }
        byte[] input = SigningInput(message, envelope.KeyId, envelope.IssuedAt, envelope.ExpiresAt, envelope.Nonce);
        if (!Es256.Verify(key, input, signature)) return EnvelopeCheck.BadSignature;
        if (envelope.ExpiresAt <= envelope.IssuedAt || envelope.ExpiresAt - envelope.IssuedAt > MaxLifetime) return EnvelopeCheck.LifetimeTooLong;
        if (envelope.IssuedAt > now + ClockSkew) return EnvelopeCheck.NotYetValid;
        if (now >= envelope.ExpiresAt) return EnvelopeCheck.Expired;
        return EnvelopeCheck.Valid;
    }

    /// <summary>True when <see cref="Verify"/> returns <see cref="EnvelopeCheck.Valid"/>.</summary>
    public static bool IsValid(ISignedMessage message, TrustedKeys keys, DateTimeOffset now) => Verify(message, keys, now) == EnvelopeCheck.Valid;

    /// <summary>The key purpose for each signed message kind (Section 4.6).</summary>
    public static KeyPurpose PurposeFor(string kind) => kind switch
    {
        WorkflowMessages.Case.RepoLeaseGranted or WorkflowMessages.Case.LeaseLost => KeyPurpose.LeaseSignal,
        WorkflowMessages.Case.Pause => KeyPurpose.KillSwitch,
        _ => KeyPurpose.SignalEnvelope,
    };
}
