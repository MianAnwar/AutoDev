namespace AutoDev.Activities.GitHubWriter.Changesets;

/// <summary>
/// The changeset cannot be parsed, or does not apply exactly to the expected parent. Publishing maps it to
/// <c>HeadMismatch</c>: the head tree would not equal the base tree plus the changeset (spec Section 10.4).
/// </summary>
public sealed class ChangesetException(string reasonCode) : Exception(reasonCode)
{
    /// <summary>A stable code: <c>unsupported_change</c>, <c>malformed</c>, <c>context_mismatch</c>, <c>file_exists</c>, <c>file_missing</c>.</summary>
    public string ReasonCode { get; } = reasonCode;
}
