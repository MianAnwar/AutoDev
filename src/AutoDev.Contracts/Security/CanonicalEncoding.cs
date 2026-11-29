using System.Globalization;
using System.Text;

namespace AutoDev.Contracts.Security;

/// <summary>
/// An unambiguous byte encoding of an ordered field list, used as the signing input of envelopes. Each field is
/// <c>{utf8 byte length}:{value};</c> and a null field is <c>~;</c>, so no two field lists encode alike. Signed
/// messages list their fields explicitly, so adding a record member never changes an existing signature.
/// </summary>
public static class CanonicalEncoding
{
    /// <summary>Encodes <paramref name="fields"/>.</summary>
    public static byte[] Encode(IEnumerable<string?> fields) => Encoding.UTF8.GetBytes(EncodeToString(fields));

    /// <summary>Encodes a nested list as a single field value.</summary>
    public static string List(IEnumerable<string?> items) => EncodeToString(items);

    /// <summary>A timestamp at full precision in UTC (round-trips through JSON unchanged).</summary>
    public static string Timestamp(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);

    /// <summary>An integer in invariant culture.</summary>
    public static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string EncodeToString(IEnumerable<string?> fields)
    {
        var text = new StringBuilder();
        foreach (string? field in fields)
        {
            if (field is null)
            {
                text.Append("~;");
                continue;
            }
            text.Append(Encoding.UTF8.GetByteCount(field).ToString(CultureInfo.InvariantCulture)).Append(':').Append(field).Append(';');
        }
        return text.ToString();
    }
}
