using Temporalio.Converters;

namespace AutoDev.Contracts.Temporal;

/// <summary>
/// Payload size checks (spec Section 4.2): payloads are records of refs, and tests fail any payload over 256 KB, well
/// under Temporal Cloud's 2 MB per payload.
/// </summary>
public static class PayloadGuard
{
    /// <summary>The test limit: 256 KB.</summary>
    public const int MaxBytes = 256 * 1024;

    /// <summary>The serialized size of <paramref name="value"/> with Temporal's default payload converter.</summary>
    public static int SizeOf(object? value) => DataConverter.Default.PayloadConverter.ToPayload(value).Data.Length;

    /// <summary>Throws <see cref="PayloadTooLargeException"/> when <paramref name="value"/> serializes to more than <paramref name="maxBytes"/>.</summary>
    public static void EnsureWithinLimit(object? value, int maxBytes = MaxBytes)
    {
        int size = SizeOf(value);
        if (size > maxBytes) throw new PayloadTooLargeException(value?.GetType().Name ?? "null", size, maxBytes);
    }
}
