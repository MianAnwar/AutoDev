using AutoDev.Contracts.Audit;
using AutoDev.Contracts.Model;
using AutoDev.Data.Postgres;
using Npgsql;

namespace AutoDev.Data.Ledger;

/// <summary>
/// PostgreSQL <see cref="ILedgerStore"/> over <c>ledger_events</c>. Each append takes the tenant's transaction-scoped
/// advisory lock (<c>pg_advisory_xact_lock(class, hashtext(tenant))</c>), reads the head, seals the batch with
/// <see cref="LedgerHasher"/> and inserts it, so rolled-back sequences leave no gaps.
/// </summary>
public sealed class NpgsqlLedgerStore(NpgsqlDataSource dataSource) : ILedgerStore
{
    /// <summary>The advisory lock class for ledger chains ("LEDG").</summary>
    internal const int LockClass = 0x4C454447;

    private const string Columns =
        "seq, tenant, case_id, ts, actor_type, actor_id, action, object_ref, payload_sha256, policy_version, policy_decision_id, trace_id, event_key, event_class, prev_hash, hash";

    /// <inheritdoc />
    public async Task<IReadOnlyList<LedgerReceipt>> AppendAsync(IReadOnlyList<LedgerEventInput> events, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        IReadOnlyList<LedgerReceipt> receipts = await AppendAsync(connection, transaction, events, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return receipts;
    }

    /// <summary>Appends inside an existing transaction (used by the case transition recorder).</summary>
    internal static async Task<IReadOnlyList<LedgerReceipt>> AppendAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        IReadOnlyList<LedgerEventInput> events, CancellationToken cancellationToken)
    {
        var receipts = new LedgerReceipt[events.Count];
        foreach (IGrouping<string, (LedgerEventInput Input, int Index)> tenantEvents in events.Select((e, i) => (e, i)).GroupBy(x => x.e.Tenant))
        {
            string tenant = tenantEvents.Key;
            await using (NpgsqlCommand lockCommand = Db.Command(connection, "SELECT pg_advisory_xact_lock(@class, hashtext(@tenant))", transaction)
                .With("class", LockClass).With("tenant", tenant))
            {
                await lockCommand.ExecuteNonQueryAsync(cancellationToken);
            }

            Dictionary<string, LedgerReceipt> existing = await ExistingAsync(connection, transaction, tenant,
                tenantEvents.Select(e => e.Input.EventKey).Distinct().ToArray(), cancellationToken);
            (long seq, string hash) = await HeadAsync(connection, transaction, tenant, cancellationToken);
            foreach ((LedgerEventInput input, int index) in tenantEvents)
            {
                if (existing.TryGetValue(input.EventKey, out LedgerReceipt? receipt))
                {
                    receipts[index] = receipt with { AlreadyRecorded = true };
                    continue;
                }
                LedgerEntry entry = LedgerHasher.Seal(seq + 1, hash, input);
                await InsertAsync(connection, transaction, entry, cancellationToken);
                (seq, hash) = (entry.Seq, entry.Hash);
                receipts[index] = new LedgerReceipt(entry.Seq, entry.Hash, false);
                existing[input.EventKey] = receipts[index];
            }
        }
        return receipts;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<LedgerEntry>> ReadAsync(string tenant, long fromSeq, int limit, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection,
            $"SELECT {Columns} FROM ledger_events WHERE tenant = @tenant AND seq >= @from ORDER BY seq LIMIT @limit")
            .With("tenant", tenant).With("from", fromSeq).With("limit", limit);
        return await ReadEntriesAsync(command, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<LedgerEntry>> ReadCaseAsync(string tenant, string caseId, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection,
            $"SELECT {Columns} FROM ledger_events WHERE tenant = @tenant AND case_id = @case ORDER BY seq")
            .With("tenant", tenant).With("case", caseId);
        return await ReadEntriesAsync(command, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<LedgerHead> GetHeadAsync(string tenant, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        (long seq, string hash) = await HeadAsync(connection, null, tenant, cancellationToken);
        return new LedgerHead(tenant, seq, hash);
    }

    /// <inheritdoc />
    public async Task<LedgerVerification> VerifyAsync(string tenant, CancellationToken cancellationToken = default)
    {
        const int Page = 1000;
        var verifier = new LedgerChainVerifier();
        long from = 1;
        while (true)
        {
            IReadOnlyList<LedgerEntry> page = await ReadAsync(tenant, from, Page, cancellationToken);
            foreach (LedgerEntry entry in page)
            {
                if (!verifier.Add(entry)) return verifier.Result();
            }
            if (page.Count < Page) return verifier.Result();
            from = page[^1].Seq + 1;
        }
    }

    /// <inheritdoc />
    public async Task RecordAnchorAsync(LedgerAnchor anchor, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection,
            """
            INSERT INTO ledger_anchors (tenant, seq, hash, count, anchored_at, blob_name) VALUES (@tenant, @seq, @hash, @count, @at, @blob)
            ON CONFLICT (tenant, seq) DO NOTHING
            """)
            .With("tenant", anchor.Tenant).With("seq", anchor.Seq).With("hash", anchor.Hash).With("count", anchor.Count)
            .With("at", anchor.AnchoredAt).With("blob", anchor.BlobName);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<LedgerAnchor?> GetLastAnchorAsync(string tenant, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand command = Db.Command(connection,
            "SELECT seq, hash, count, anchored_at, blob_name FROM ledger_anchors WHERE tenant = @tenant ORDER BY seq DESC LIMIT 1").With("tenant", tenant);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        return new LedgerAnchor(tenant, reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2), reader.Timestamp(3), reader.GetString(4));
    }

    private static async Task<(long Seq, string Hash)> HeadAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction, string tenant,
        CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = Db.Command(connection,
            "SELECT seq, hash FROM ledger_events WHERE tenant = @tenant ORDER BY seq DESC LIMIT 1", transaction).With("tenant", tenant);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? (reader.GetInt64(0), reader.GetString(1)) : (0, LedgerHasher.GenesisHash);
    }

    private static async Task<Dictionary<string, LedgerReceipt>> ExistingAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string tenant,
        string[] keys, CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = Db.Command(connection,
            "SELECT event_key, seq, hash FROM ledger_events WHERE tenant = @tenant AND event_key = ANY(@keys)", transaction)
            .With("tenant", tenant).With("keys", keys);
        var result = new Dictionary<string, LedgerReceipt>(StringComparer.Ordinal);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result[reader.GetString(0)] = new LedgerReceipt(reader.GetInt64(1), reader.GetString(2), true);
        return result;
    }

    private static async Task InsertAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, LedgerEntry e, CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = Db.Command(connection,
            $"""
            INSERT INTO ledger_events ({Columns})
            VALUES (@seq, @tenant, @case, @ts, @actorType, @actorId, @action, @objectRef, @payload, @policyVersion, @policyDecision, @trace, @key, @class, @prev, @hash)
            """, transaction)
            .With("seq", e.Seq).With("tenant", e.Tenant).With("case", e.CaseId).With("ts", e.Ts)
            .With("actorType", e.ActorType.ToString().ToLowerInvariant()).With("actorId", e.ActorId).With("action", e.Action)
            .With("objectRef", e.ObjectRef).With("payload", e.PayloadSha256).With("policyVersion", e.PolicyVersion)
            .With("policyDecision", e.PolicyDecisionId).With("trace", e.TraceId).With("key", e.EventKey)
            .With("class", e.Class.ToString().ToLowerInvariant()).With("prev", e.PrevHash).With("hash", e.Hash);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<IReadOnlyList<LedgerEntry>> ReadEntriesAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        var entries = new List<LedgerEntry>();
        await using NpgsqlDataReader r = await command.ExecuteReaderAsync(cancellationToken);
        while (await r.ReadAsync(cancellationToken))
        {
            entries.Add(new LedgerEntry(r.GetInt64(0), r.GetString(1), r.NullableString(2), r.Timestamp(3),
                Enum.Parse<ActorKind>(r.GetString(4), ignoreCase: true), r.GetString(5), r.GetString(6), r.NullableString(7), r.NullableString(8),
                r.NullableString(9), r.NullableString(10), r.NullableString(11), r.GetString(12), Enum.Parse<LedgerEventClass>(r.GetString(13), ignoreCase: true),
                r.GetString(14), r.GetString(15)));
        }
        return entries;
    }
}
