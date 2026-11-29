namespace AutoDev.Activities.Integrations.Ingest;

/// <summary>
/// Redaction of one human text with quoted-block handling (spec Section 6.4): PHI inside a forwarded, quoted or pasted
/// block keeps the whole block in <c>restricted</c> (token-masked, for <c>content-safety-screen</c> only); the clean
/// text carries a structural description instead.
/// </summary>
/// <param name="Clean">The clean text's redaction (what <c>intake.redacted</c> holds).</param>
/// <param name="Block">The quarantined blocks' redaction, when any block held PHI.</param>
/// <param name="Map">Token-to-value maps of the clean text and of the quarantined blocks (restricted only).</param>
public sealed record RedactionOutcome(
    Redaction Clean,
    Redaction? Block,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Map,
    IReadOnlyDictionary<string, int> Counts,
    bool PhiFound,
    bool SecretFound,
    bool PatientContext,
    IReadOnlyList<object> QuarantinedBlocks,
    IReadOnlyList<string> InjectionMarkers)
{
    /// <summary>Redacts <paramref name="text"/>, quarantining PHI-bearing quoted blocks.</summary>
    public static RedactionOutcome Compute(string text)
    {
        // The patient context is judged once on the whole message and carries to its parts (review finding HYG-6): when the
        // only patient keyword sits in a quarantined block, the room, unit and dates left in the clean text are still that
        // patient's quasi-identifiers.
        bool patientContext = SensitiveDataDetector.HasPatientContext(text);
        IReadOnlyList<Detection> detections = SensitiveDataDetector.Detect(text, patientContext);
        var quarantined = QuotedBlocks.Find(text)
            .Select(b => (Block: b, Types: detections.Where(d => d.Start >= b.Start && d.End <= b.End && Redactor.IsPhi(d.Type, patientContext)).Select(d => d.Type).ToList()))
            .Where(x => x.Types.Count > 0)
            .ToList();

        string cleanText = text;
        foreach (var (block, types) in quarantined.OrderByDescending(x => x.Block.Start))
            cleanText = string.Concat(cleanText.AsSpan(0, block.Start), block.Describe(types), cleanText.AsSpan(block.End));
        Redaction clean = Redactor.Redact(cleanText, patientContext);
        Redaction? blocks = quarantined.Count == 0 ? null
            : Redactor.Redact(string.Join("\n\n", quarantined.Select(x => text.Substring(x.Block.Start, x.Block.Length))), patientContext);

        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var pair in clean.Counts.Concat(blocks?.Counts ?? new Dictionary<string, int>())) counts[pair.Key] = counts.GetValueOrDefault(pair.Key) + pair.Value;
        var map = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal) { ["text"] = clean.Map };
        if (blocks is not null) map["quarantinedBlocks"] = blocks.Map;

        return new RedactionOutcome(clean, blocks, map.Where(m => m.Value.Count > 0).ToDictionary(), counts,
            clean.PhiFound || blocks is not null, clean.SecretFound || (blocks?.SecretFound ?? false), patientContext,
            quarantined.Select(x => (object)new { kind = x.Block.Kind, lineCount = x.Block.LineCount, types = x.Types.Distinct().Order(StringComparer.Ordinal).ToList() }).ToList(),
            InjectionHeuristics.Scan(text));
    }
}
