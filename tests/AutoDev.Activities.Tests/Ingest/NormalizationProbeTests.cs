using AutoDev.Activities.Integrations.Ingest;

namespace AutoDev.Activities.Tests.Ingest;

/// <summary>
/// The probe misses of review finding HYG-7 (spec Section 6.4): case, separators, Unicode dashes and spaces, line breaks,
/// invisible characters and DOB formats used to slip identifiers past the recognizers. Detection now runs on normalized
/// text and maps back, so redaction masks the original characters. Every value is invented.
/// </summary>
public sealed class NormalizationProbeTests
{
    public static TheoryData<string, string, string> Probes() => new()
    {
        // Case: person names after context keywords.
        { "patient maria lopez reported the badge failure.", EntityTypes.Person, "maria lopez" },
        { "PATIENT MARIA LOPEZ, MRN 00482913, CALLED.", EntityTypes.Person, "MARIA LOPEZ" },
        { "Patient: maria lopez was moved.", EntityTypes.Person, "maria lopez" },
        { "Name: JOHN CARTER on the badge export.", EntityTypes.Person, "JOHN CARTER" },
        { "pt. john carter was seen twice.", EntityTypes.Person, "john carter" },
        // Separators after the MRN and SSN keywords.
        { "MRN 004 829 13 shows the wrong unit.", EntityTypes.Mrn, "004 829 13" },
        { "MRN 00.48.29.13 shows the wrong unit.", EntityTypes.Mrn, "00.48.29.13" },
        { "MRN is 00482913 per the clerk.", EntityTypes.Mrn, "00482913" },
        { "SSN 512.44.8790 was keyed twice.", EntityTypes.Ssn, "512.44.8790" },
        { "SSN no. 512 44 8790 was keyed twice.", EntityTypes.Ssn, "512 44 8790" },
        // Unicode dashes: non-breaking hyphen, en dash, minus sign, fullwidth hyphen.
        { "Her SSN is 512‑44‑8790 per the export.", EntityTypes.Ssn, "512‑44‑8790" },
        { "Her SSN is 512–44–8790 per the export.", EntityTypes.Ssn, "512–44–8790" },
        { "Call back at (555) 234−7890 today.", EntityTypes.Phone, "(555) 234−7890" },
        { "Medical record number: A12－345678 is wrong.", EntityTypes.Mrn, "A12－345678" },
        // Unicode spaces and line breaks.
        { "Patient Maria Lopez was moved.", EntityTypes.Person, "Maria Lopez" },
        { "Patient Maria\nLopez was moved.", EntityTypes.Person, "Maria\nLopez" },
        { "Patient Maria\r\n   Lopez was moved.", EntityTypes.Person, "Maria\r\n   Lopez" },
        { "Call back at (555)\n234-7890 today.", EntityTypes.Phone, "(555)\n234-7890" },
        { "Mailing address: 1200 Congress\nAvenue for the packet.", EntityTypes.Address, "1200 Congress\nAvenue" },
        // Invisible and compatibility characters.
        { "SSN 512​-44-‍8790 was keyed twice.", EntityTypes.Ssn, "512​-44-‍8790" },
        { "ＭＲＮ ００４８２９１３ is wrong.", EntityTypes.Mrn, "００４８２９１３" },
        { "Her SSN is \U0001D7D3\U0001D7CF\U0001D7D0-\U0001D7D2\U0001D7D2-\U0001D7D6\U0001D7D5\U0001D7D7\U0001D7CE today.", EntityTypes.Ssn,
            "\U0001D7D3\U0001D7CF\U0001D7D0-\U0001D7D2\U0001D7D2-\U0001D7D6\U0001D7D5\U0001D7D7\U0001D7CE" },
        // DOB forms yyyy/mm/dd and "d Month yyyy".
        { "DOB: 1951/03/07 on the intake form.", EntityTypes.Dob, "1951/03/07" },
        { "DOB 1951.03.07 on the intake form.", EntityTypes.Dob, "1951.03.07" },
        { "DOB 7 March 1951 on the intake form.", EntityTypes.Dob, "7 March 1951" },
        { "Date of birth: 7th of March, 1951 on the form.", EntityTypes.Dob, "7th of March, 1951" },
        { "Born on 12 Sept. 1948 per the form.", EntityTypes.Dob, "12 Sept. 1948" },
    };

    [Theory]
    [MemberData(nameof(Probes))]
    public void ProbeMissesAreDetectedAtTheirOriginalSpan(string text, string type, string value)
    {
        IReadOnlyList<Detection> detections = SensitiveDataDetector.Detect(text);
        Assert.Contains(detections, d => d.Type == type && text.Substring(d.Start, d.Length) == value);
    }

    [Theory]
    [MemberData(nameof(Probes))]
    public void RedactionMasksTheOriginalCharacters(string text, string type, string value)
    {
        Redaction redaction = Redactor.Redact(text);
        Assert.DoesNotContain(value, redaction.Text, StringComparison.Ordinal);
        Assert.Contains(redaction.Map, pair => pair.Value == value && pair.Key.StartsWith($"[{type}_", StringComparison.Ordinal));
    }

    [Fact]
    public void TextAroundAMaskKeepsItsOriginalLayout()
    {
        Redaction redaction = Redactor.Redact("Her SSN is 512‑44‑8790.\n\n  Patient Maria\nLopez   was moved.");
        Assert.Equal("Her SSN is [SSN_1].\n\n  Patient [PERSON_1]   was moved.", redaction.Text);
    }

    [Fact]
    public void NormalizedCharactersMapBackToTheirOriginalSpans()
    {
        const string original = "a\u00A0\n b\u2011\uFB01\u200Bc\uFF15";
        NormalizedText normalized = NormalizedText.From(original);
        Assert.Equal("a b-fic5", normalized.Text);
        // The collapsed space covers the whole whitespace run; both letters of the ligature map to its one character.
        Assert.Equal(new Detection("X", 1, 3), normalized.ToOriginal(new Detection("X", 1, 1)));
        Assert.Equal(new Detection("X", 6, 1), normalized.ToOriginal(new Detection("X", 5, 1)));
        Assert.Equal(new Detection("X", 4, 6), normalized.ToOriginal(new Detection("X", 2, 6)));
    }

    public static TheoryData<string> OrdinaryText() => new()
    {
        "the patient portal login fails for travel nurses",
        "The patient safety alerts are noisy after the release.",
        "PATIENT WAS ADMITTED TO THE UNIT BEFORE THE SHIFT.",
        "PT travel allied candidates see the wrong pay rate.",
        "member functions are virtual; resident set size grew.",
        "Timeout after 500 ms. then retry the export.",
        "Set the font to 12 pt bold italic for the header.",
        "The DR failover runbook and the MR approval are pending.",
        "name: string, type: int",
        "patient records are cached for the census view",
    };

    [Theory]
    [MemberData(nameof(OrdinaryText))]
    public void OrdinaryTextHasNoPersonDetections(string text) =>
        Assert.DoesNotContain(SensitiveDataDetector.Detect(text), d => d.Type == EntityTypes.Person);
}
