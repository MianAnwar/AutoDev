using AutoDev.Contracts.Activities;

namespace AutoDev.Activities.Integrations.Ingest;

/// <summary>
/// The outbound DLP policy (spec Sections 6.4 and 9.1): every chat post, Jira write, commit, PR body and PR comment is
/// re-scanned and blocked on PHI, secrets and personal identifiers. Commits (code) are not blocked on emails, phones or
/// addresses alone, which appear legitimately in source; everything in a patient context blocks.
/// </summary>
/// <remarks>
/// A commit is judged by what it publishes: for an <c>impl.changeset</c>, the added lines and new file contents, file by
/// file (review finding HYG-2). Text that is not a diff is scanned whole. A case whose intake held PHI makes every prose
/// target a patient context (review finding HYG-6); code keeps the patient context of its own text, because unit names
/// such as ICU or Telemetry are ordinary vocabulary in a staffing codebase.
/// </remarks>
public static class OutboundDlp
{
    private static readonly HashSet<string> AlwaysBlock = new(StringComparer.Ordinal)
    {
        EntityTypes.Secret, EntityTypes.Ssn, EntityTypes.CreditCard, EntityTypes.Mrn, EntityTypes.Dob, EntityTypes.Npi, EntityTypes.Person,
        EntityTypes.Room, EntityTypes.Unit, EntityTypes.DateOfCare, EntityTypes.AgeOver89,
    };

    private static readonly HashSet<string> BlockOutsideCode = new(StringComparer.Ordinal) { EntityTypes.Email, EntityTypes.Phone, EntityTypes.Address };

    /// <summary>The entity types in <paramref name="text"/> that block a write to <paramref name="target"/>, sorted and distinct.</summary>
    /// <param name="casePatientContext">The case's ingested human text held PHI (<see cref="CasePhiContext"/>).</param>
    public static IReadOnlyList<string> BlockingTypes(OutboundTarget target, string text, bool casePatientContext)
    {
        bool code = target == OutboundTarget.Commit;
        IReadOnlyList<string> parts = code ? ChangesetText.AddedPerFile(text) ?? [text] : [text];
        return parts
            .SelectMany(part => Blocking(target, part, casePatientContext && !code))
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    private static IEnumerable<string> Blocking(OutboundTarget target, string text, bool knownPatientContext)
    {
        bool patientContext = knownPatientContext || SensitiveDataDetector.HasPatientContext(text);
        return SensitiveDataDetector.Detect(text, patientContext)
            .Where(d => AlwaysBlock.Contains(d.Type) || (target != OutboundTarget.Commit && BlockOutsideCode.Contains(d.Type)) || Redactor.IsPhi(d.Type, patientContext))
            .Select(d => d.Type);
    }
}
