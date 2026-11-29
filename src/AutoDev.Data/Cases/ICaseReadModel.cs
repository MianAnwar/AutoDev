using AutoDev.Contracts;
using AutoDev.Contracts.Cases;

namespace AutoDev.Data.Cases;

/// <summary>The case read model for the portal (spec Section 3.1): the latest <see cref="CaseStatus"/> per case.</summary>
public interface ICaseReadModel
{
    /// <summary>Stores <paramref name="status"/> unless a newer one is already stored.</summary>
    Task UpsertAsync(CaseStatus status, DateTimeOffset at, CancellationToken cancellationToken = default);

    /// <summary>The latest status of <paramref name="caseId"/>.</summary>
    Task<CaseStatus?> GetAsync(string caseId, CancellationToken cancellationToken = default);

    /// <summary>Cases of a tenant, optionally in one state, most recently updated first.</summary>
    Task<IReadOnlyList<CaseStatus>> ListAsync(string tenant, string? state, int limit, CancellationToken cancellationToken = default);

    /// <summary>
    /// The case whose PR is <paramref name="repo"/>#<paramref name="number"/> (indexed from <see cref="CaseStatus.Pr"/>; the
    /// repo compares case-insensitively), most recently updated first; null when no case of the tenant has it.
    /// </summary>
    Task<CaseStatus?> FindByPrAsync(string tenant, RepoId repo, int number, CancellationToken cancellationToken = default);
}
