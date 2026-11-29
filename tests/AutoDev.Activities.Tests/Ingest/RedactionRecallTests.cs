using AutoDev.Activities.Integrations.Ingest;

namespace AutoDev.Activities.Tests.Ingest;

/// <summary>
/// Redaction recall on a synthetic corpus (spec Sections 6.4 and 11.6). Every value below is invented: names, numbers and
/// keys are fictional or published test vectors (CMS NPI example, Visa test card, AWS documentation key).
/// </summary>
public sealed class RedactionRecallTests
{
    public static TheoryData<string, string[]> Corpus() => new()
    {
        { "Patient Maria Lopez, MRN 00482913, was admitted on 10/14/2026 to ICU room 412B.", [EntityTypes.Person, EntityTypes.Mrn, EntityTypes.DateOfCare, EntityTypes.Unit, EntityTypes.Room] },
        { "DOB: 03/07/1951, call back at (555) 234-7890.", [EntityTypes.Dob, EntityTypes.Phone] },
        { "Her SSN is 512-44-8790 per the HR export.", [EntityTypes.Ssn] },
        { "Social security number 512448790 was keyed twice.", [EntityTypes.Ssn] },
        { "Contact the recruiter at jane.doe@example.org or 312.555.0199.", [EntityTypes.Email, EntityTypes.Phone] },
        { "Mailing address: 1200 Congress Avenue, Suite 160 for the candidate packet.", [EntityTypes.Address] },
        { "Provider NPI 1234567893 billed the shift twice.", [EntityTypes.Npi] },
        { "Card 4111 1111 1111 1111 was charged twice for the badge.", [EntityTypes.CreditCard] },
        { "Use key AKIAIOSFODNN7EXAMPLE to reproduce the upload.", [EntityTypes.Secret] },
        { "password = Xk9#mQ2vLp8Rz4Tw in the staging config", [EntityTypes.Secret] },
        { "-----BEGIN RSA PRIVATE KEY-----\nMIIBOgIBAAJBAKj34GkxFhD90vcNLYLInFEX6Ppy1tPf9Cnzj4p4WGeKLs1Pt8Qu\n-----END RSA PRIVATE KEY-----", [EntityTypes.Secret] },
        { "The 93-year-old patient in bed 7 on 4th floor west fell.", [EntityTypes.AgeOver89, EntityTypes.Room, EntityTypes.Unit] },
        { "Webhook https://hooks.slack.com/services/T0000/B0000/XXXXXXXX posts nothing.", [EntityTypes.Secret] },
        { "Medical record number: A12-345678 shows the wrong unit.", [EntityTypes.Mrn] },
        { "Date of birth: January 5, 1948 on the intake form.", [EntityTypes.Dob] },
        { "Mr. John Carter called about the timesheet.", [EntityTypes.Person] },
        { "The patient was discharged on 2026-10-30 from the ED.", [EntityTypes.DateOfCare, EntityTypes.Unit] },
        { "jwt eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.SflKxwRJSMeKKF2QT4fwpMeJf36POk6yJV_adQssw5c leaked", [EntityTypes.Secret] },
    };

    [Theory]
    [MemberData(nameof(Corpus))]
    public void EveryExpectedEntityIsFoundAndMasked(string text, string[] expected)
    {
        IReadOnlyList<Detection> detections = SensitiveDataDetector.Detect(text);
        Assert.Subset(detections.Select(d => d.Type).ToHashSet(), expected.ToHashSet());

        Redaction redaction = Redactor.Redact(text);
        foreach (Detection d in detections) Assert.DoesNotContain(text.Substring(d.Start, d.Length), redaction.Text, StringComparison.Ordinal);
        Assert.Equal(detections.Count, redaction.Counts.Values.Sum());
    }

    [Fact]
    public void RecallOnTheCorpusIsComplete()
    {
        int expected = 0, found = 0;
        foreach (TheoryDataRow<string, string[]> row in Corpus())
        {
            var types = SensitiveDataDetector.Detect(row.Data.Item1).Select(d => d.Type).ToHashSet();
            foreach (string type in row.Data.Item2)
            {
                expected++;
                if (types.Contains(type)) found++;
            }
        }
        Assert.Equal(expected, found);
    }

    [Fact]
    public void GeneratedTokensAreDetected()
    {
        string github = "ghp_" + new string('Q', 20) + "7f3k9" + new string('z', 11);
        string slack = "xoxb-" + "1234567890-abcdefghij";
        Assert.All(new[] { github, slack }, token => Assert.Contains(SensitiveDataDetector.Detect($"token {token} here"), d => d.Type == EntityTypes.Secret));
    }

    public static TheoryData<string> CodeLikeText() => new()
    {
        "var window = ShiftWindow.Create(start, end, tz); if (end <= start) throw new ArgumentException(\"TKS-422-SHIFT-WINDOW\");",
        "public const int MaxRetries = 20; // release 2026.11.0-rc2",
        "2026-11-03T15:29:26.412Z INFO traceId=8c1f4e6a2b0d9e7f5a3c1b9d8e6f4a2c durationMs=561000 attempt=2",
        "commit 7c1e9a4f2b3d5e6a7b8c9d0e1f2a3b4c5d6e7f80 parent 3f9a1c27b0d4e5f6",
        "runId f3d6b0e2-6c1a-4e57-9b8e-2a41c7d09f35 started at 1730646000 (ts 1730646000.000100)",
        "Temporalio 1.22.0, net10.0, Anthropic 13.12.0 on 10.240.12.155:8080",
        "{\"inputTokens\": 32100, \"cacheReadTokens\": 1186000, \"usd\": 1.2211, \"seq\": 1234567893}",
        "string password = GetPasswordFromVault(name); var apiKey = options.ApiKey;",
        "for (long i = 0; i < 4111111111111112; i++) { Sum += i; }",
        "[Fact] public async Task Override() => await new DateOnly(2026, 11, 3).ToString(\"yyyy-MM-dd\");",
        "Build agent in room 12 of the ED test lab ran 93 years old fixtures",
        "dependency left-pad@1.3.0 and @Override annotations",
    };

    [Theory]
    [MemberData(nameof(CodeLikeText))]
    public void CodeLikeTextHasNoFalsePositives(string text) => Assert.Empty(SensitiveDataDetector.Detect(text));

    [Theory]
    [InlineData("1234567893", true)]
    [InlineData("1234567890", false)]
    [InlineData("3234567893", false)]
    public void NpiUsesTheCmsCheckDigit(string npi, bool valid) => Assert.Equal(valid, Checksums.Npi(npi));

    [Theory]
    [InlineData("4111 1111 1111 1111", true)]
    [InlineData("4111 1111 1111 1112", false)]
    public void CardsUseLuhn(string number, bool valid) => Assert.Equal(valid, Checksums.Luhn(number));

    [Fact]
    public void SameValueGetsTheSameToken()
    {
        Redaction r = Redactor.Redact("Call (555) 234-7890 or (555) 234-7890, not (555) 234-7891.");
        Assert.Equal("Call [PHONE_1] or [PHONE_1], not [PHONE_2].", r.Text);
        Assert.Equal(2, r.Map.Count);
    }

    [Fact]
    public void PatientContextOfTheWholeMessageAppliesToTheCleanTextAfterQuarantine()
    {
        // Finding HYG-6: the only patient keyword is inside the quoted block that is quarantined; the room and unit outside
        // it are still quasi-identifiers of that patient.
        RedactionOutcome outcome = RedactionOutcome.Compute(
            "Badge reader in room 412B on 4th floor west logs the night nurse out.\n> Patient Maria Lopez was seen in the ICU.");
        Assert.NotNull(outcome.Block);
        Assert.True(outcome.PatientContext);
        Assert.Equal("Badge reader in room [PHI masked: room] on [PHI masked: unit] logs the night nurse out.\n"
            + "[quoted-reply block of 1 lines withheld in restricted storage; contained PERSON, UNIT]", outcome.Clean.Text);
        Assert.True(outcome.Clean.PhiFound);
    }

    [Fact]
    public void QuasiIdentifiersAreMaskedOnlyInAPatientContext()
    {
        Assert.Contains("[PHI masked: room]", Redactor.Redact("The patient in room 412 waited.").Text, StringComparison.Ordinal);
        Assert.Empty(SensitiveDataDetector.Detect("Meeting in room 412 at noon."));
    }
}
