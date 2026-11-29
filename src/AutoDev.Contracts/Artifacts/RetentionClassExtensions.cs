namespace AutoDev.Contracts.Artifacts;

/// <summary>Retention periods (spec Section 6.4).</summary>
public static class RetentionClassExtensions
{
    /// <summary>How long an artifact of this class is kept.</summary>
    public static TimeSpan Period(this RetentionClass retention) => retention switch
    {
        RetentionClass.Raw => TimeSpan.FromDays(30),
        RetentionClass.ErrorDetail => TimeSpan.FromDays(30),
        RetentionClass.CaseArtifact => TimeSpan.FromDays(365),
        RetentionClass.Transcript => TimeSpan.FromDays(365),
        // TODO(spec §6.4): confirm the 7-year period with Compliance (HIPAA minimum is 6 years).
        RetentionClass.Governance => TimeSpan.FromDays(7 * 365 + 2),
        RetentionClass.Replay => TimeSpan.FromDays(90),
        _ => throw new ArgumentOutOfRangeException(nameof(retention), retention, null),
    };

    /// <summary>The <c>retention.until</c> date for an artifact created at <paramref name="createdAt"/>.</summary>
    public static DateOnly Until(this RetentionClass retention, DateTimeOffset createdAt) =>
        DateOnly.FromDateTime(createdAt.UtcDateTime + retention.Period());
}
