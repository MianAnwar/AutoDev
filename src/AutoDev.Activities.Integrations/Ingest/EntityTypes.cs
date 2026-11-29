namespace AutoDev.Activities.Integrations.Ingest;

/// <summary>
/// Entity types the deterministic detectors report (spec Sections 3.1, 6.4 and 9.4). Reports and logs carry these
/// names and counts only, never values.
/// </summary>
public static class EntityTypes
{
    public const string Ssn = "SSN";
    public const string Mrn = "MRN";
    public const string Dob = "DOB";
    public const string Phone = "PHONE";
    public const string Email = "EMAIL";
    public const string Address = "ADDRESS";
    public const string Npi = "NPI";
    public const string CreditCard = "CREDIT_CARD";
    public const string Person = "PERSON";
    public const string Secret = "SECRET";
    /// <summary>Safe Harbor quasi-identifiers, masked only inside a patient context.</summary>
    public const string Room = "ROOM";
    public const string Unit = "UNIT";
    public const string DateOfCare = "DATE_OF_CARE";
    public const string AgeOver89 = "AGE_OVER_89";

    /// <summary>Types that are PHI on their own (health context); everything else is PHI only inside a patient context.</summary>
    public static readonly IReadOnlySet<string> AlwaysPhi = new HashSet<string>(StringComparer.Ordinal) { Mrn, Room, Unit, DateOfCare, AgeOver89 };

    /// <summary>Safe Harbor quasi-identifiers are masked as <c>[PHI masked: ...]</c> instead of numbered tokens (Section 6.4).</summary>
    public static string? SafeHarborMask(string type) => type switch
    {
        Room => "[PHI masked: room]",
        Unit => "[PHI masked: unit]",
        DateOfCare => "[PHI masked: date of care]",
        AgeOver89 => "[PHI masked: age over 89]",
        _ => null,
    };
}
