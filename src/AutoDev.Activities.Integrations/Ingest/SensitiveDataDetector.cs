using System.Text.RegularExpressions;

namespace AutoDev.Activities.Integrations.Ingest;

/// <summary>
/// The deterministic PHI, PII and secret recognizers (spec Sections 3.1, 6.4 and 9.4): SSN, MRN-like IDs, DOB, phone,
/// email, street addresses, NPI (checksum), payment cards (Luhn), API keys and tokens, contextual person names, and the
/// Safe Harbor quasi-identifiers (room, unit, date of care, age over 89) inside a patient context. Numeric identifiers
/// need a separator, a keyword or a check digit, so code-like text does not trip them. Recognizers run on
/// <see cref="NormalizedText"/> and report spans of the original text (review finding HYG-7).
/// </summary>
// TODO(spec §3.1): add the Presidio and Azure Language PII containers (names without context, licenses, DEA, Bullhorn and
// SSI Secondary IDs) and gitleaks as sidecars; these rules stay as the always-on floor and the recall gate's baseline.
public static partial class SensitiveDataDetector
{
    /// <summary>Per-pattern match timeout; a timeout fails closed as <c>RedactionUnavailable</c>.</summary>
    public static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(2);

    /// <summary>True when the text talks about a patient, so quasi-identifiers and PII count as PHI.</summary>
    public static bool HasPatientContext(string text) => PatientContext().IsMatch(NormalizedText.From(text).Text);

    /// <summary>
    /// Every detection in original offsets, sorted by position, overlaps resolved (secrets first, then the longer span).
    /// </summary>
    /// <param name="knownPatientContext">True when a wider text (the whole message, or the case) is already known to be
    /// about a patient (review finding HYG-6); the text's own keywords count either way.</param>
    public static IReadOnlyList<Detection> Detect(string text, bool knownPatientContext = false)
    {
        NormalizedText normalized = NormalizedText.From(text);
        string n = normalized.Text;
        var found = new List<Detection>();
        Add(found, Secrets(), n, EntityTypes.Secret);
        Add(found, PrivateKey(), n, EntityTypes.Secret);
        foreach (Match m in SecretAssignment().Matches(n))
        {
            Group value = m.Groups["v"];
            if (LooksRandom(value.Value)) found.Add(new Detection(EntityTypes.Secret, value.Index, value.Length));
        }
        Add(found, Ssn(), n, EntityTypes.Ssn);
        AddGroup(found, SsnKeyword(), n, EntityTypes.Ssn);
        foreach (Match m in Mrn().Matches(n))
        {
            Group value = m.Groups["v"];
            if (CountAlphanumerics(value.ValueSpan) is >= 5 and <= 20) found.Add(new Detection(EntityTypes.Mrn, value.Index, value.Length));
        }
        AddGroup(found, Dob(), n, EntityTypes.Dob);
        Add(found, Email(), n, EntityTypes.Email);
        Add(found, Phone(), n, EntityTypes.Phone);
        Add(found, Address(), n, EntityTypes.Address);
        foreach (Match m in NpiKeyword().Matches(n))
        {
            Group value = m.Groups["v"];
            if (Checksums.Npi(value.ValueSpan)) found.Add(new Detection(EntityTypes.Npi, value.Index, value.Length));
        }
        foreach (Match m in Card().Matches(n))
        {
            if (Checksums.Luhn(m.ValueSpan)) found.Add(new Detection(EntityTypes.CreditCard, m.Index, m.Length));
        }
        foreach (Match m in PersonInContext().Matches(n))
        {
            Group name = m.Groups["n"];
            int length = PersonNames.AcceptedLength(name.ValueSpan, m.Groups["c"].Success || PersonNames.AllowsAnyCase(m.Groups["k"].Value));
            if (length > 0) found.Add(new Detection(EntityTypes.Person, name.Index, length));
        }

        if (knownPatientContext || PatientContext().IsMatch(n))
        {
            AddGroup(found, Room(), n, EntityTypes.Room);
            Add(found, Unit(), n, EntityTypes.Unit);
            AddGroup(found, DateOfCare(), n, EntityTypes.DateOfCare);
            Add(found, AgeOver89(), n, EntityTypes.AgeOver89);
        }
        // Mapping back can widen a span to whole graphemes, so overlaps are resolved again in original offsets.
        return Resolve(Resolve(found).Select(normalized.ToOriginal).ToList());
    }

    // Keep one detection per span: secrets win, then the longest; drop anything overlapping a kept span.
    private static List<Detection> Resolve(List<Detection> found)
    {
        var kept = new List<Detection>();
        foreach (Detection d in found.OrderByDescending(d => d.Type == EntityTypes.Secret).ThenByDescending(d => d.Length).ThenBy(d => d.Start))
        {
            if (!kept.Any(k => d.Start < k.End && k.Start < d.End)) kept.Add(d);
        }
        kept.Sort((a, b) => a.Start.CompareTo(b.Start));
        return kept;
    }

    private static void Add(List<Detection> found, Regex regex, string text, string type)
    {
        foreach (Match m in regex.Matches(text)) found.Add(new Detection(type, m.Index, m.Length));
    }

    private static void AddGroup(List<Detection> found, Regex regex, string text, string type)
    {
        foreach (Match m in regex.Matches(text))
        {
            Group value = m.Groups["v"];
            if (value.Success && value.Length > 0) found.Add(new Detection(type, value.Index, value.Length));
        }
    }

    // A credential-like value: long enough, mixed character classes, and not an identifier or call expression.
    private static bool LooksRandom(string value)
    {
        if (value.Length < 12 || value.IndexOfAny(['(', ')', '{', '}', '$', '<', '>']) >= 0) return false;
        bool digit = value.Any(char.IsDigit), letter = value.Any(char.IsLetter);
        if (!digit || !letter) return false;
        double entropy = value.GroupBy(c => c).Sum(g => { double p = (double)g.Count() / value.Length; return -p * Math.Log2(p); });
        return entropy >= 3.0;
    }

    private static int CountAlphanumerics(ReadOnlySpan<char> value)
    {
        int count = 0;
        foreach (char c in value)
        {
            if (char.IsAsciiLetterOrDigit(c)) count++;
        }
        return count;
    }

    private const RegexOptions Opts = RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture;
    private const int TimeoutMs = 2000;

    // What may sit between a keyword and its value (normalized text has single spaces): "MRN: ", "SSN no. ", "DOB is ".
    private const string KeywordSeparator = @"\s*(?:[:#=.-]|is\b|no\.?|number\b)?\s*";

    // A month name, as "Mar", "March" or "Sept.".
    private const string Month = @"(?:Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Sept|Oct|Nov|Dec)[a-z]*\.?";

    // Numeric dates d/m/y and y/m/d with / . or - separators.
    private const string NumericDate = @"\d{1,2}[/.-]\d{1,2}[/.-]\d{2,4}|\d{4}[/.-]\d{1,2}[/.-]\d{1,2}";

    [GeneratedRegex(@"\b(?:AKIA|ASIA)[0-9A-Z]{16}\b|\bgh[pousr]_[A-Za-z0-9]{36,255}\b|\bgithub_pat_[A-Za-z0-9_]{22,255}\b|\bxox[abposr]-[A-Za-z0-9-]{10,}\b|https://hooks\.slack\.com/services/[A-Za-z0-9/]+|\bsk-ant-[A-Za-z0-9_-]{20,}\b|\bsk-[A-Za-z0-9]{32,}\b|\bAIza[0-9A-Za-z_-]{35}\b|\beyJ[A-Za-z0-9_-]{10,}\.eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}|AccountKey=[A-Za-z0-9+/=]{40,}|[?&]sig=[A-Za-z0-9%+/=]{20,}", Opts, TimeoutMs)]
    private static partial Regex Secrets();

    [GeneratedRegex(@"-----BEGIN (?:RSA |EC |DSA |OPENSSH |ENCRYPTED |PGP )?PRIVATE KEY( BLOCK)?-----[\s\S]*?(?:-----END [A-Z ]*PRIVATE KEY( BLOCK)?-----|$)", Opts, TimeoutMs)]
    private static partial Regex PrivateKey();

    [GeneratedRegex(@"(?i)\b(?:password|passwd|pwd|secret|api[_-]?key|access[_-]?token|auth[_-]?token|client[_-]?secret|connection[_-]?string)\b[""']?\s*[:=]\s*[""']?(?<v>[^\s""',;]{8,})", Opts, TimeoutMs)]
    private static partial Regex SecretAssignment();

    [GeneratedRegex(@"(?<![\d-])(?!000|666|9\d\d)\d{3}-(?!00)\d{2}-(?!0000)\d{4}(?![\d-])", Opts, TimeoutMs)]
    private static partial Regex Ssn();

    [GeneratedRegex(@"(?i)\b(?:SSN|social security(?: number| no\.?| #)?)" + KeywordSeparator + @"(?<v>\d{3}[ .-]?\d{2}[ .-]?\d{4})\b", Opts, TimeoutMs)]
    private static partial Regex SsnKeyword();

    // The value: an optional letter prefix, then digit groups split by single spaces, dots or hyphens (finding HYG-7).
    [GeneratedRegex(@"(?i)\b(?:MRN|medical record(?: number| no\.?| #)?|med rec(?: no\.?| #)?|chart(?: number| no\.?| #)|patient(?: id| number| no\.?| #))"
        + KeywordSeparator + @"(?<v>[A-Z]{0,3}[-.]?\d[\dA-Z]*(?:[-. ]\d[\dA-Z]*)*)", Opts, TimeoutMs)]
    private static partial Regex Mrn();

    [GeneratedRegex(@"(?i)\b(?:DOB|D\.O\.B\.?|date of birth|birth ?date|born(?: on)?)" + KeywordSeparator
        + @"(?<v>" + NumericDate + "|" + Month + @" \d{1,2}(?:st|nd|rd|th)?,? \d{4}|\d{1,2}(?:st|nd|rd|th)?(?: of)? " + Month + @",? \d{4})", Opts, TimeoutMs)]
    private static partial Regex Dob();

    [GeneratedRegex(@"\b[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,24}\b", Opts, TimeoutMs)]
    private static partial Regex Email();

    [GeneratedRegex(@"(?<![\w.-])(?:\+?1[ .-]?)?(?:\([2-9]\d{2}\) ?|[2-9]\d{2}[ .-])[2-9]\d{2}[ .-]\d{4}(?![\w-])", Opts, TimeoutMs)]
    private static partial Regex Phone();

    [GeneratedRegex(@"\b\d{1,6} (?:[A-Z][a-z]+ ){1,4}(?:Street|St|Avenue|Ave|Road|Rd|Boulevard|Blvd|Lane|Ln|Drive|Dr|Court|Ct|Way|Place|Pl|Terrace|Circle|Cir|Parkway|Pkwy|Highway|Hwy)\b\.?(?:,? (?:Apt|Suite|Ste|Unit) ?#?\w+)?", Opts, TimeoutMs)]
    private static partial Regex Address();

    [GeneratedRegex(@"(?i)\bNPI\b(?: number| no\.?| #)?\s*[:#]?\s*(?<v>\d{10})\b", Opts, TimeoutMs)]
    private static partial Regex NpiKeyword();

    [GeneratedRegex(@"(?<![\d-])(?:4\d{3}|5[1-5]\d{2}|2[2-7]\d{2}|3[47]\d{2}|6011|65\d{2})(?:[ -]?\d{4}){2}[ -]?\d{1,4}(?:[ -]?\d{3})?(?![\d-])", Opts, TimeoutMs)]
    private static partial Regex Card();

    // A context keyword (k), an optional colon (c) and up to three name parts (n); PersonNames decides how many are a name.
    // Only the keyword is consumed, so a rejected candidate never hides a keyword inside it.
    [GeneratedRegex(@"\b(?<k>(?i:patient|resident|member|name)|[Pp]t\.?|(?:Mrs|Mr|Ms|Dr)\.?)(?: ?(?<c>:) ?| )(?=(?<n>[A-Za-z]+(?:[ '-][A-Za-z]+){1,2})\b)",
        Opts, TimeoutMs)]
    private static partial Regex PersonInContext();

    [GeneratedRegex(@"(?i)\b(?:patient|pt\.|admitted|admission|discharged?|diagnos\w*|medication|prescri\w+|clinical|chart|MRN|DOB|date of birth|resident of|bedside|triage nurse)\b", Opts, TimeoutMs)]
    private static partial Regex PatientContext();

    [GeneratedRegex(@"(?i)\b(?:room|rm\.?|bed)\s*#?\s*(?<v>\d{1,4}[A-Z]?(?:-\d{1,2})?)\b", Opts, TimeoutMs)]
    private static partial Regex Room();

    [GeneratedRegex(@"\b(?:ICU|NICU|PICU|CCU|PACU|ER|ED|L&D|Med[- ]?Surg|Telemetry|Oncology|Pediatrics|Maternity|Behavioral Health)\b|(?i:\b\d{1,2}(?:st|nd|rd|th)? ?floor (?:east|west|north|south)\b|\b(?:ward|unit) [A-Z0-9]{1,4}\b)", Opts, TimeoutMs)]
    private static partial Regex Unit();

    [GeneratedRegex(@"(?i)\b(?:admitted|discharged|seen|visit(?:ed)?|surgery|procedure|treated|transferred|presented)\b(?: \w+){0,2}? (?:on )?(?<v>"
        + NumericDate + "|" + Month + @" \d{1,2}(?:st|nd|rd|th)?(?:,? \d{4})?|\d{1,2}(?:st|nd|rd|th)?(?: of)? " + Month + @"(?:,? \d{4})?)", Opts, TimeoutMs)]
    private static partial Regex DateOfCare();

    [GeneratedRegex(@"(?i)\b(?:9\d|1[01]\d)[ -]?(?:years?[ -]old|yrs?[ -]old|y/?o)\b", Opts, TimeoutMs)]
    private static partial Regex AgeOver89();
}
