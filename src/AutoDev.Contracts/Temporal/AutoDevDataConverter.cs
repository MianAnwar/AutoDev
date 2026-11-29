using Temporalio.Converters;

namespace AutoDev.Contracts.Temporal;

/// <summary>
/// The data converter every AutoDev Temporal client and worker uses (spec Section 11.5): the default JSON payload
/// converter, the AES-256-GCM codec, and a failure converter that encodes messages and stack traces into the encrypted
/// payload instead of plain history attributes.
/// </summary>
public static class AutoDevDataConverter
{
    /// <summary>The production converter; pass null keys only in Local mode, where payloads stay unencrypted.</summary>
    public static DataConverter Create(PayloadKeyRing? keys) => keys is null
        ? DataConverter.Default
        : DataConverter.Default with
        {
            PayloadCodec = new AesGcmPayloadCodec(keys),
            FailureConverter = new DefaultFailureConverter.WithEncodedCommonAttributes(),
        };

    // TODO(spec §9.2): a payload converter that refuses dataClass=phi values; contract records carry no PHI by construction,
    // so this is a second layer that needs a data-class marker on records first.
}
