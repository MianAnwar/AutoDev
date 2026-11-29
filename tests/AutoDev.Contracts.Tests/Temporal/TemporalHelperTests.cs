using AutoDev.Contracts.Model;
using AutoDev.Contracts.Temporal;
using Google.Protobuf;
using Temporalio.Api.Common.V1;
using Temporalio.Converters;
using Temporalio.Exceptions;

namespace AutoDev.Contracts.Tests.Temporal;

/// <summary>Payload guard, failure classification and the payload codec.</summary>
public sealed class TemporalHelperTests
{
    [Fact]
    public void Payload_guard_fails_payloads_over_256_KB()
    {
        PayloadGuard.EnsureWithinLimit(new ArtifactRef("art_1", new string('a', 64), "plan.options"));
        var huge = new string('x', PayloadGuard.MaxBytes + 1);
        var error = Assert.Throws<PayloadTooLargeException>(() => PayloadGuard.EnsureWithinLimit(huge));
        Assert.True(error.Size > PayloadGuard.MaxBytes);
        Assert.DoesNotContain("xxxx", error.Message);
    }

    [Fact]
    public void Failure_classifier_falls_back_to_the_exception_type()
    {
        var nested = new InvalidOperationException("outer", new ApplicationFailureException("Spend limit reached", errorType: ErrorTypes.SpendLimit, nonRetryable: true));
        Assert.Equal(ErrorTypes.SpendLimit, FailureClassifier.RootErrorType(nested));
        Assert.Equal(nameof(InvalidOperationException), FailureClassifier.RootErrorType(new InvalidOperationException("x")));
        Assert.Equal(ParkReason.InfrastructureFault, FailureClassifier.ParkReasonFor(new TimeoutException()));
    }

    [Fact]
    public async Task Codec_encrypts_round_trips_and_rejects_unknown_keys_and_tampering()
    {
        byte[] key1 = new byte[32];
        byte[] key2 = Enumerable.Repeat((byte)7, 32).ToArray();
        var ring = new PayloadKeyRing("k2", new Dictionary<string, byte[]> { ["k1"] = key1, ["k2"] = key2 });
        var codec = new AesGcmPayloadCodec(ring);
        Payload plain = DataConverter.Default.PayloadConverter.ToPayload(new Cases.CaseAck("AD-2026-000001", CaseStateName.Triaging));

        Payload encrypted = (await codec.EncodeAsync([plain])).Single();
        Assert.Equal("binary/encrypted", encrypted.Metadata["encoding"].ToStringUtf8());
        Assert.DoesNotContain("AD-2026", encrypted.Data.ToStringUtf8());
        Assert.Equal(plain, (await codec.DecodeAsync([encrypted])).Single());

        var onlyOld = new AesGcmPayloadCodec(new PayloadKeyRing("k1", new Dictionary<string, byte[]> { ["k1"] = key1 }));
        await Assert.ThrowsAnyAsync<System.Security.Cryptography.CryptographicException>(() => onlyOld.DecodeAsync([encrypted]));
        byte[] bytes = encrypted.Data.ToByteArray();
        bytes[^1] ^= 1;
        var tampered = encrypted.Clone();
        tampered.Data = ByteString.CopyFrom(bytes);
        await Assert.ThrowsAnyAsync<System.Security.Cryptography.CryptographicException>(() => codec.DecodeAsync([tampered]));
        Assert.Same(DataConverter.Default, AutoDevDataConverter.Create(null));
        Assert.NotNull(AutoDevDataConverter.Create(ring).PayloadCodec);
    }
}
