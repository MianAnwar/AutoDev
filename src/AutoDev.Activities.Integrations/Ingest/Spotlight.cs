using System.Net;

namespace AutoDev.Activities.Integrations.Ingest;

/// <summary>
/// Spotlighting of untrusted text (spec Section 5.1): content goes inside <c>&lt;untrusted source="..." id="..."&gt;</c>
/// with datamarking (every space becomes <see cref="Datamark"/>), and anything that could close or open a fence is
/// escaped, so the content cannot pose as instructions.
/// </summary>
public static class Spotlight
{
    /// <summary>The datamarking character interleaved between words.</summary>
    public const char Datamark = 'ˆ';

    /// <summary>Wraps <paramref name="text"/>, capped at <paramref name="maxChars"/> characters before marking.</summary>
    public static string Wrap(string source, string id, string text, int maxChars = 2000)
    {
        string capped = text.Length <= maxChars ? text : text[..maxChars];
        string escaped = capped.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal);
        string marked = escaped.Replace(' ', Datamark);
        return $"<untrusted source=\"{WebUtility.HtmlEncode(source)}\" id=\"{WebUtility.HtmlEncode(id)}\" datamark=\"{Datamark}\">\n{marked}\n</untrusted>";
    }
}
