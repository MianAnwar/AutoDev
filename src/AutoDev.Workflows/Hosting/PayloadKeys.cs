using System.Security.Cryptography;
using AutoDev.Contracts.Temporal;
using Microsoft.Extensions.Logging;

namespace AutoDev.Workflows.Hosting;

/// <summary>Builds the payload codec key ring of a worker host (spec Sections 3.1 and 11.5).</summary>
public static class PayloadKeys
{
    /// <summary>The key ID of the throw-away Local-mode key.</summary>
    public const string LocalKeyId = "local-dev";

    /// <summary>
    /// The configured keys. In Local mode without configured keys, a fresh AES-256 key is generated at start, with a loud
    /// warning: history written with it cannot be decrypted after a restart.
    /// </summary>
    public static PayloadKeyRing Load(TemporalHostOptions options, bool production, ILogger logger)
    {
        if (options.PayloadKeyId is { Length: > 0 } current && options.PayloadKeys.Count > 0)
        {
            var keys = options.PayloadKeys.ToDictionary(k => k.Key, k => Convert.FromBase64String(k.Value), StringComparer.Ordinal);
            return new PayloadKeyRing(current, keys);
        }
        if (production) throw new InvalidOperationException("Payload keys are required in Production");
        logger.LogWarning(
            "LOCAL MODE: payload encryption uses a key generated at start ({KeyId}). It is never persisted: histories written now cannot be decrypted after a restart. Never use Local mode with real data.",
            LocalKeyId);
        return new PayloadKeyRing(LocalKeyId, new Dictionary<string, byte[]> { [LocalKeyId] = RandomNumberGenerator.GetBytes(32) });
    }
}
