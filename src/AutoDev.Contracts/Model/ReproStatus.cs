using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>Repro outcome shown on the card (spec Sections 2.3 rows 16 and 17).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ReproStatus>))]
public enum ReproStatus
{
    NotAttempted,
    /// <summary>Failed 3 of 3 runs on base by assertion.</summary>
    Reproduced,
    /// <summary>"Not reproduced" is a result, not a failure.</summary>
    NotReproduced,
    /// <summary>The Reproducer wrote a test but <c>ConfirmRepro</c> did not see 3 of 3 failures.</summary>
    Unverified,
}
