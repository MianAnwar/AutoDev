using AutoDev.Contracts.Coordination;
using AutoDev.Workflows.Coordination;
using AutoDev.Workflows.Tests.Support;

namespace AutoDev.Workflows.Tests.Unit;

/// <summary>Repo lease rules of spec Section 10.2.</summary>
public sealed class LeaseBookTests
{
    private static readonly DateTimeOffset Now = States.T0;

    private static LeaseAcquire Ask(string lease, params string[] paths) => new($"case/{lease.Split(':')[0]}", lease, paths, Now);

    [Theory]
    [InlineData("src/A.cs", "src/A.cs", true)]
    [InlineData("src/Breaks/**", "src/Breaks/Meal.cs", true)]
    [InlineData("src/Breaks/", "src/Breaks/Sub/Meal.cs", true)]
    [InlineData("src/Breaks/**", "src/BreaksOther.cs", false)]
    [InlineData("src/A.cs", "src/B.cs", false)]
    public void Path_sets_overlap_on_equal_files_and_containing_directories(string a, string b, bool overlap) =>
        Assert.Equal(overlap, PathSets.Overlaps(a, b));

    [Fact]
    public void At_most_three_leases_and_never_overlapping_paths_FIFO()
    {
        RepoCoordinatorState state = RepoCoordinatorState.Empty(TestData.Repo);
        foreach (LeaseAcquire ask in new[] { Ask("AD-2026-000001:1", "src/A.cs"), Ask("AD-2026-000002:1", "src/A.cs"), Ask("AD-2026-000003:1", "src/B.cs"),
                     Ask("AD-2026-000004:1", "src/C.cs"), Ask("AD-2026-000005:1", "src/D.cs") })
            state = LeaseBook.Enqueue(state, ask);
        state = LeaseBook.Enqueue(state, Ask("AD-2026-000001:1", "src/A.cs"));          // a repeated Acquire is ignored
        Assert.Equal(5, state.Queue.Count);

        IReadOnlyList<LeaseAcquire> granted = LeaseBook.Grantable(state);
        Assert.Equal(["AD-2026-000001:1", "AD-2026-000003:1", "AD-2026-000004:1"], granted.Select(g => g.LeaseId));
        foreach (LeaseAcquire ask in granted) state = LeaseBook.Grant(state, ask, "token", Now);
        Assert.Empty(LeaseBook.Grantable(state));                                        // full, and 2 overlaps 1

        state = LeaseBook.Release(state, new LeaseRelease("repo/x/y", "AD-2026-000001:1", KeepSoftClaim: true), Now);
        Assert.Single(state.Claims);
        Assert.Equal(["AD-2026-000002:1"], LeaseBook.Grantable(state).Select(g => g.LeaseId));   // FIFO: 2 before 5
    }

    [Fact]
    public void Leases_expire_after_the_TTL_unless_renewed()
    {
        RepoCoordinatorState state = LeaseBook.Grant(LeaseBook.Enqueue(RepoCoordinatorState.Empty(TestData.Repo), Ask("AD-2026-000001:1", "src/A.cs")),
            Ask("AD-2026-000001:1", "src/A.cs"), "token", Now);
        Assert.Empty(LeaseBook.Expired(state, Now.AddHours(5)));
        Assert.Single(LeaseBook.Expired(state, Now.AddHours(6)));
        state = LeaseBook.Renew(state, "AD-2026-000001:1", Now.AddHours(5));
        Assert.Empty(LeaseBook.Expired(state, Now.AddHours(6)));
        Assert.Equal(Now.AddHours(11), LeaseBook.NextExpiry(state));
        Assert.Empty(LeaseBook.DropClaim(state, "case/AD-2026-000001").Leases);
    }
}
