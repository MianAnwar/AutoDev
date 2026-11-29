namespace AutoDev.Data.KillSwitches;

/// <summary>
/// Pending resume assertions, shared by every portal replica (spec Section 8.7: K2 and above need distinct APO and SEC
/// assertions, which may arrive on different replicas). One live assertion per person and pause command.
/// </summary>
public interface IResumeAssertionStore
{
    /// <summary>
    /// Records <paramref name="assertion"/> (replacing that person's earlier one for the command), drops the command's
    /// expired assertions, and returns its live assertions, oldest first.
    /// </summary>
    Task<IReadOnlyList<ResumeAssertion>> AddAsync(ResumeAssertion assertion, DateTimeOffset now, CancellationToken cancellationToken = default);

    /// <summary>The live assertions of <paramref name="commandId"/>, oldest first.</summary>
    Task<IReadOnlyList<ResumeAssertion>> GetAsync(string commandId, DateTimeOffset now, CancellationToken cancellationToken = default);

    /// <summary>Forgets the assertions of a lifted pause.</summary>
    Task ClearAsync(string commandId, CancellationToken cancellationToken = default);

    /// <summary>Deletes every assertion that expired at or before <paramref name="now"/>; returns the count.</summary>
    Task<int> PurgeExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken = default);
}
