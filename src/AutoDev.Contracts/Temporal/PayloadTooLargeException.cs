namespace AutoDev.Contracts.Temporal;

/// <summary>A payload exceeded the 256 KB test limit. The message carries the type name and sizes only.</summary>
public sealed class PayloadTooLargeException(string typeName, int size, int limit)
    : Exception($"{typeName} payload is {size} bytes; the limit is {limit}")
{
    /// <summary>The serialized size.</summary>
    public int Size { get; } = size;
}
