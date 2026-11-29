using AutoDev.Contracts.Audit;
using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Tests.Audit;

/// <summary>The ledger hash chain (spec Section 8.8): hash = SHA-256(prev_hash || canonical_json(event)).</summary>
public sealed class LedgerHasherTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 3, 15, 29, 26, TimeSpan.Zero);

    private static LedgerEventInput Event(int n) => new("ssi-core", "AD-2026-004211", $"e-{n}", ActorKind.System, "autodev-orchestrator",
        "case.transition", "case/AD-2026-004211", new string('a', 64), "pol-1", $"pd-{n}", null, At.AddTicks(n * 1234567));

    private static List<LedgerEntry> Chain(int count)
    {
        var chain = new List<LedgerEntry>();
        string prev = LedgerHasher.GenesisHash;
        for (int i = 1; i <= count; i++)
        {
            LedgerEntry entry = LedgerHasher.Seal(i, prev, Event(i));
            chain.Add(entry);
            prev = entry.Hash;
        }
        return chain;
    }

    [Fact]
    public void Canonical_json_is_sorted_compact_and_stable()
    {
        LedgerEntry entry = LedgerHasher.Seal(1, LedgerHasher.GenesisHash, Event(0) with { At = At });
        Assert.Equal(
            "{\"action\":\"case.transition\",\"actor_id\":\"autodev-orchestrator\",\"actor_type\":\"system\",\"case_id\":\"AD-2026-004211\"," +
            "\"event_class\":\"case\",\"event_key\":\"e-0\",\"object_ref\":\"case/AD-2026-004211\",\"payload_sha256\":\"" + new string('a', 64) + "\"," +
            "\"policy_decision_id\":\"pd-0\",\"policy_version\":\"pol-1\",\"seq\":1,\"tenant\":\"ssi-core\",\"trace_id\":null,\"ts\":\"2026-11-03T15:29:26.000000Z\"}",
            LedgerHasher.CanonicalJson(entry));
        // Golden hash (computed independently from the canonical JSON): any change here breaks every existing chain.
        Assert.Equal("eef0031f1f04e3021f58ffdd58d4753747b9287d13a2b1b8771d485a3a41fb97", entry.Hash);
    }

    [Fact]
    public void Timestamps_are_truncated_to_postgres_microseconds()
    {
        LedgerEntry entry = LedgerHasher.Seal(1, LedgerHasher.GenesisHash, Event(1) with { At = At.AddTicks(9) });
        Assert.Equal(At, entry.Ts);
    }

    [Fact]
    public void A_valid_chain_verifies()
    {
        LedgerVerification result = LedgerHasher.Verify(Chain(25));
        Assert.True(result.Valid);
        Assert.Equal(25, result.Count);
        LedgerVerification tail = LedgerHasher.Verify(Chain(25).Skip(10), Chain(25)[9].Hash);
        Assert.True(tail.Valid);
    }

    [Fact]
    public void Tampering_is_detected_and_located()
    {
        List<LedgerEntry> edited = Chain(5);
        edited[2] = edited[2] with { Action = "gate.decided" };
        Assert.Equal(("hash_mismatch", 3L), Failure(LedgerHasher.Verify(edited)));

        List<LedgerEntry> resealed = Chain(5);
        resealed[2] = LedgerHasher.Seal(3, resealed[1].Hash, Event(3) with { ActorId = "intruder" });
        Assert.Equal(("prev_hash_mismatch", 4L), Failure(LedgerHasher.Verify(resealed)));

        List<LedgerEntry> gap = Chain(5);
        gap.RemoveAt(1);
        Assert.Equal(("seq_gap", 3L), Failure(LedgerHasher.Verify(gap)));

        Assert.Equal(("seq_gap", 2L), Failure(LedgerHasher.Verify(Chain(5).Skip(1))));
    }

    private static (string?, long?) Failure(LedgerVerification v)
    {
        Assert.False(v.Valid);
        return (v.Reason, v.FirstInvalidSeq);
    }
}
