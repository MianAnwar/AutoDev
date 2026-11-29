namespace AutoDev.Activities.Integrations.Ops;

/// <summary>The visibility query behind <c>FindCasesNeedingAttention</c> (spec Sections 4.2 and 10.5).</summary>
public interface ICaseVisibility
{
    /// <summary>Running cases that carry notification debt or entered their state before <paramref name="enteredBefore"/>.</summary>
    IAsyncEnumerable<OpenCase> ListCandidatesAsync(DateTimeOffset enteredBefore, CancellationToken cancellationToken = default);
}
