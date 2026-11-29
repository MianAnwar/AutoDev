namespace AutoDev.Observability;

/// <summary>Health-check tags: <c>/healthz</c> runs <see cref="Live"/> checks, <c>/readyz</c> runs <see cref="Ready"/> checks.</summary>
public static class HealthTags
{
    public const string Live = "live";
    public const string Ready = "ready";
}
