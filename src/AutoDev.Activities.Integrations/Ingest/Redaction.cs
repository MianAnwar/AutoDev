namespace AutoDev.Activities.Integrations.Ingest;

/// <summary>The outcome of redacting one text. <see cref="Map"/> (token to value) is stored only in <c>restricted</c>.</summary>
/// <param name="Text">The token-masked text (<c>[MRN_1]</c>, <c>[PHI masked: room]</c>).</param>
/// <param name="Counts">Detections by entity type; never values.</param>
public sealed record Redaction(string Text, IReadOnlyDictionary<string, string> Map, IReadOnlyDictionary<string, int> Counts, bool PhiFound, bool SecretFound);
