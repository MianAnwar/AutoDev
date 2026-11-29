using System.Text;

namespace AutoDev.Activities.Integrations.Ingest;

/// <summary>
/// Replaces detections with entity masks (spec Section 6.4): numbered tokens such as <c>[PERSON_1]</c>, the same token
/// for the same value, and <c>[PHI masked: ...]</c> for Safe Harbor quasi-identifiers. The token map is never
/// detokenized for a model or a tool.
/// </summary>
public static class Redactor
{
    /// <summary>Redacts <paramref name="text"/>.</summary>
    /// <param name="knownPatientContext">True when <paramref name="text"/> is part of a wider text already known to be
    /// about a patient, such as the clean part of a message whose quarantined block named the patient (review finding
    /// HYG-6); the text's own keywords count either way.</param>
    public static Redaction Redact(string text, bool knownPatientContext = false)
    {
        bool patientContext = knownPatientContext || SensitiveDataDetector.HasPatientContext(text);
        return Redact(text, SensitiveDataDetector.Detect(text, patientContext), patientContext);
    }

    /// <summary>Redacts <paramref name="text"/> with precomputed <paramref name="detections"/>.</summary>
    public static Redaction Redact(string text, IReadOnlyList<Detection> detections, bool patientContext)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var tokenOf = new Dictionary<(string Type, string Value), string>();
        var perType = new Dictionary<string, int>(StringComparer.Ordinal);
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var output = new StringBuilder(text.Length);
        int cursor = 0;
        foreach (Detection d in detections)
        {
            output.Append(text, cursor, d.Start - cursor);
            string value = text.Substring(d.Start, d.Length);
            counts[d.Type] = counts.GetValueOrDefault(d.Type) + 1;
            string? mask = EntityTypes.SafeHarborMask(d.Type);
            string token = mask ?? Token(d.Type, value, tokenOf, perType);
            map.TryAdd(mask is null ? token : $"{mask}#{counts[d.Type]}", value);
            output.Append(token);
            cursor = d.End;
        }
        output.Append(text, cursor, text.Length - cursor);

        bool phi = detections.Any(d => IsPhi(d.Type, patientContext));
        bool secret = detections.Any(d => d.Type == EntityTypes.Secret);
        return new Redaction(output.ToString(), map, counts, phi, secret);
    }

    /// <summary>True when an entity of <paramref name="type"/> is PHI: always for health identifiers, and for any personal identifier in a patient context.</summary>
    public static bool IsPhi(string type, bool patientContext) =>
        EntityTypes.AlwaysPhi.Contains(type) || (patientContext && type != EntityTypes.Secret);

    private static string Token(string type, string value, Dictionary<(string, string), string> tokenOf, Dictionary<string, int> perType)
    {
        if (tokenOf.TryGetValue((type, value), out string? existing)) return existing;
        int n = perType.GetValueOrDefault(type) + 1;
        perType[type] = n;
        string token = $"[{type}_{n}]";
        tokenOf[(type, value)] = token;
        return token;
    }
}
