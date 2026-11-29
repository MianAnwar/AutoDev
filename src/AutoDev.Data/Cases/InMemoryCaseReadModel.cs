using AutoDev.Contracts;
using AutoDev.Contracts.Cases;

namespace AutoDev.Data.Cases;

/// <summary>In-memory <see cref="ICaseReadModel"/>.</summary>
public sealed class InMemoryCaseReadModel : ICaseReadModel
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, (CaseStatus Status, DateTimeOffset At)> _cases = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public Task UpsertAsync(CaseStatus status, DateTimeOffset at, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (!_cases.TryGetValue(status.CaseId, out var current) || current.At <= at) _cases[status.CaseId] = (status, at);
        }
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<CaseStatus?> GetAsync(string caseId, CancellationToken cancellationToken = default)
    {
        lock (_gate) return Task.FromResult(_cases.TryGetValue(caseId, out var entry) ? entry.Status : null);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<CaseStatus>> ListAsync(string tenant, string? state, int limit, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<CaseStatus>>(_cases.Values
                .Where(c => c.Status.Tenant == tenant && (state is null || c.Status.State.ToString() == state))
                .OrderByDescending(c => c.At).Take(limit).Select(c => c.Status).ToList());
        }
    }

    /// <inheritdoc />
    public Task<CaseStatus?> FindByPrAsync(string tenant, RepoId repo, int number, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_cases.Values
                .Where(c => c.Status.Tenant == tenant && c.Status.Pr is { } pr && pr.Number == number
                    && string.Equals(pr.Repo.FullName(), repo.FullName(), StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(c => c.At).Select(c => c.Status).FirstOrDefault());
        }
    }
}
