using System.Globalization;
using System.Text;

namespace AutoDev.Activities.Integrations.Ingest;

/// <summary>
/// Text normalized for detection (spec Section 6.4, review finding HYG-7), so look-alike characters and layout cannot
/// slip identifiers past the recognizers:
/// <list type="bullet">
/// <item>NFKC per grapheme, with fullwidth and mathematical letters and digits, super- and subscript digits and ligatures
/// folded by code as well, because the hosts run with invariant globalization;</item>
/// <item>every Unicode dash (category Pd, and the minus sign) folded to <c>-</c>;</item>
/// <item>invisible format characters (zero-width, bidi controls, soft hyphen, tag characters) removed;</item>
/// <item>every run of whitespace, line breaks and non-breaking spaces included, collapsed to one <c>' '</c>.</item>
/// </list>
/// Each normalized character keeps the span of the original text it came from, so detections map back and redaction
/// masks the original characters.
/// </summary>
public sealed class NormalizedText
{
    private readonly int[] _starts;
    private readonly int[] _ends;

    private NormalizedText(string text, int[] starts, int[] ends)
    {
        Text = text;
        _starts = starts;
        _ends = ends;
    }

    /// <summary>The normalized text the recognizers run on.</summary>
    public string Text { get; }

    /// <summary>Normalizes <paramref name="original"/>.</summary>
    public static NormalizedText From(string original)
    {
        var text = new StringBuilder(original.Length);
        var starts = new List<int>(original.Length);
        var ends = new List<int>(original.Length);
        Span<char> utf16 = stackalloc char[2];
        bool inSpace = false;
        int i = 0;
        while (i < original.Length)
        {
            int length = Math.Max(1, StringInfo.GetNextTextElementLength(original.AsSpan(i)));
            int end = i + length;
            foreach (Rune rune in Fold(original.AsSpan(i, length)).EnumerateRunes())
            {
                UnicodeCategory category = Rune.GetUnicodeCategory(rune);
                if (category == UnicodeCategory.Format) continue;
                if (Rune.IsWhiteSpace(rune))
                {
                    if (inSpace)
                    {
                        ends[^1] = end;
                        continue;
                    }
                    Append(' ');
                    inSpace = true;
                    continue;
                }
                inSpace = false;
                if (category == UnicodeCategory.DashPunctuation || rune.Value == 0x2212)
                {
                    Append('-');
                    continue;
                }
                int written = rune.EncodeToUtf16(utf16);
                for (int k = 0; k < written; k++) Append(utf16[k]);
            }
            i = end;

            void Append(char c)
            {
                text.Append(c);
                starts.Add(i);
                ends.Add(end);
            }
        }
        return new NormalizedText(text.ToString(), [.. starts], [.. ends]);
    }

    /// <summary>The span of the original text that <paramref name="detection"/> (in normalized offsets) covers.</summary>
    public Detection ToOriginal(Detection detection)
    {
        int start = _starts[detection.Start];
        return detection with { Start = start, Length = _ends[detection.End - 1] - start };
    }

    // NFKC of one grapheme; ASCII needs none. The hosts run with invariant globalization, where the platform may not
    // normalize, so the compatibility forms that matter for identifiers are folded here first; an invalid sequence (a lone
    // surrogate) is kept as it is.
    private static string Fold(ReadOnlySpan<char> element)
    {
        if (element.Length == 1 && element[0] < 0x80) return element.ToString();
        var folded = new StringBuilder(element.Length);
        foreach (Rune rune in element.ToString().EnumerateRunes()) folded.Append(Compatibility(rune));
        string value = folded.ToString();
        try
        {
            return value.Normalize(NormalizationForm.FormKC);
        }
        catch (Exception e) when (e is ArgumentException or PlatformNotSupportedException)
        {
            return value;
        }
    }

    // The compatibility mappings of NFKC for look-alike letters and digits: fullwidth forms, mathematical alphanumerics,
    // superscript and subscript digits, and Latin ligatures.
    private static string Compatibility(Rune rune)
    {
        int c = rune.Value;
        return c switch
        {
            >= 0xFF01 and <= 0xFF5E => ((char)(c - 0xFF01 + 0x21)).ToString(),
            >= 0x1D400 and <= 0x1D6A3 => ((char)((c - 0x1D400) % 52 is var n && n < 26 ? 'A' + n : 'a' + n - 26)).ToString(),
            >= 0x1D7CE and <= 0x1D7FF => ((char)('0' + (c - 0x1D7CE) % 10)).ToString(),
            >= 0x2080 and <= 0x2089 => ((char)('0' + c - 0x2080)).ToString(),
            0x2070 => "0",
            0x00B9 => "1",
            0x00B2 => "2",
            0x00B3 => "3",
            >= 0x2074 and <= 0x2079 => ((char)('0' + c - 0x2070)).ToString(),
            0xFB00 => "ff",
            0xFB01 => "fi",
            0xFB02 => "fl",
            0xFB03 => "ffi",
            0xFB04 => "ffl",
            0xFB05 or 0xFB06 => "st",
            _ => rune.ToString(),
        };
    }
}
