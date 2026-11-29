namespace AutoDev.Contracts.Security;

/// <summary>
/// The signature carried by a state-changing signal or <c>RegisterMessage</c> (spec Section 4.6). It covers
/// <see cref="SignalEnvelopes.SigningInput"/>: the message kind, audience, key ID, times, nonce and the message's
/// canonical fields.
/// </summary>
/// <param name="Signature">Base64url ES256 signature (IEEE P1363).</param>
public sealed record SignedEnvelope(string KeyId, DateTimeOffset IssuedAt, DateTimeOffset ExpiresAt, string Nonce, string Signature);
