using System.Text;
using System.Text.RegularExpressions;

namespace AutoDev.Activities.LlmSteps.Prompting;

/// <summary>
/// Spotlighting for untrusted content (spec Sections 5.1 and 9.1): content goes inside
/// <c>&lt;untrusted source="..." id="..."&gt;</c> with datamarking (spaces and tabs become <see cref="Marker"/>, as
/// the charter explains), and any tag in the content that could close or forge the fence is neutralized.
/// </summary>
public static partial class Spotlighting
{
    /// <summary>The datamark interleaved between words (U+02C6, MODIFIER LETTER CIRCUMFLEX ACCENT).</summary>
    public const char Marker = 'ˆ';

    /// <summary>Wraps <paramref name="content"/> as untrusted data.</summary>
    public static string Wrap(string source, string id, string content) =>
        $"<untrusted source=\"{Attribute(source)}\" id=\"{Attribute(id)}\">\n{Datamark(Neutralize(content))}\n</untrusted>";

    /// <summary>
    /// Fences tool output (repository code, test logs) without datamarking, so an agent can quote it exactly in an edit;
    /// the fence and the charter still mark it as data.
    /// </summary>
    public static string Fence(string source, string id, string content) =>
        $"<untrusted source=\"{Attribute(source)}\" id=\"{Attribute(id)}\">\n{Neutralize(content)}\n</untrusted>";

    /// <summary>
    /// Fences trusted content (<c>trusted-config</c>, <c>human-verified</c>) as <c>&lt;artifact&gt;</c>. It is not
    /// datamarked, but fence tags inside it are still neutralized, so it can neither close its own fence nor forge an
    /// untrusted one (finding HYG-5).
    /// </summary>
    public static string Trusted(string source, string id, string trust, string content) =>
        $"<artifact source=\"{Attribute(source)}\" id=\"{Attribute(id)}\" trust=\"{Attribute(trust)}\">\n{Neutralize(content)}\n</artifact>";

    /// <summary>Replaces spaces and tabs with the marker; newlines stay so code keeps its shape.</summary>
    public static string Datamark(string content)
    {
        var builder = new StringBuilder(content.Length);
        foreach (char c in content) builder.Append(c is ' ' or '\t' ? Marker : c);
        return builder.ToString();
    }

    private static string Neutralize(string content) => FenceTag().Replace(content, m => "&lt;" + m.Value[1..]);

    private static string Attribute(string value) => UnsafeAttribute().Replace(value, "_");

    [GeneratedRegex(@"<\s*/?\s*(?:untrusted|artifact)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 250)]
    private static partial Regex FenceTag();

    [GeneratedRegex(@"[^A-Za-z0-9:._/\-]", RegexOptions.CultureInvariant, 250)]
    private static partial Regex UnsafeAttribute();
}
