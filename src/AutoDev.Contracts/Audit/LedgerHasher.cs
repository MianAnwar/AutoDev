using System.Buffers;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Audit;

/// <summary>
/// The ledger hash chain (spec Section 8.8): <c>hash = SHA-256(prev_hash || canonical_json(event))</c>, where
/// <c>prev_hash</c> is the previous entry's lowercase hex hash (64 zeros for the first entry of a tenant chain),
/// concatenated as text, and <c>canonical_json</c> has sorted keys, no whitespace, explicit nulls and timestamps in UTC
/// at microsecond precision (PostgreSQL <c>timestamptz</c> precision). Pure: the store, the daily recompute job and the
/// Governor all use it.
/// </summary>
public static class LedgerHasher
{
    /// <summary>The <c>prev_hash</c> of the first entry in a tenant chain.</summary>
    public static readonly string GenesisHash = new('0', 64);

    /// <summary>Truncates to microseconds in UTC, as stored.</summary>
    public static DateTimeOffset NormalizeTimestamp(DateTimeOffset value)
    {
        DateTimeOffset utc = value.ToUniversalTime();
        return new DateTimeOffset(utc.Ticks - utc.Ticks % 10, TimeSpan.Zero);
    }

    /// <summary>Assigns <paramref name="seq"/> and seals <paramref name="input"/> after <paramref name="prevHash"/>.</summary>
    public static LedgerEntry Seal(long seq, string prevHash, LedgerEventInput input)
    {
        var unsealed = new LedgerEntry(seq, input.Tenant, input.CaseId, NormalizeTimestamp(input.At), input.ActorType, input.ActorId,
            input.Action, input.ObjectRef, input.PayloadSha256, input.PolicyVersion, input.PolicyDecisionId, input.TraceId,
            input.EventKey, input.Class, prevHash, "");
        return unsealed with { Hash = ComputeHash(prevHash, CanonicalJson(unsealed)) };
    }

    /// <summary>SHA-256 over <c>prev_hash</c> followed by the canonical JSON, as lowercase hex.</summary>
    public static string ComputeHash(string prevHash, string canonicalJson) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(prevHash + canonicalJson)));

    /// <summary>The canonical JSON of an entry's event fields (everything except <c>prev_hash</c> and <c>hash</c>).</summary>
    public static string CanonicalJson(LedgerEntry e)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = false }))
        {
            w.WriteStartObject();
            Str(w, "action", e.Action);
            Str(w, "actor_id", e.ActorId);
            Str(w, "actor_type", e.ActorType.ToString().ToLowerInvariant());
            Str(w, "case_id", e.CaseId);
            Str(w, "event_class", e.Class.ToString().ToLowerInvariant());
            Str(w, "event_key", e.EventKey);
            Str(w, "object_ref", e.ObjectRef);
            Str(w, "payload_sha256", e.PayloadSha256);
            Str(w, "policy_decision_id", e.PolicyDecisionId);
            Str(w, "policy_version", e.PolicyVersion);
            w.WriteNumber("seq", e.Seq);
            Str(w, "tenant", e.Tenant);
            Str(w, "trace_id", e.TraceId);
            Str(w, "ts", NormalizeTimestamp(e.Ts).ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", CultureInfo.InvariantCulture));
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>
    /// Recomputes a contiguous run of one tenant's chain. Pass the hash of the entry before the first one when the run
    /// does not start at seq 1.
    /// </summary>
    public static LedgerVerification Verify(IEnumerable<LedgerEntry> entriesInSeqOrder, string? prevHashBeforeFirst = null)
    {
        var verifier = new LedgerChainVerifier(prevHashBeforeFirst);
        foreach (LedgerEntry entry in entriesInSeqOrder)
        {
            if (!verifier.Add(entry)) break;
        }
        return verifier.Result();
    }

    private static void Str(Utf8JsonWriter w, string name, string? value)
    {
        if (value is null) w.WriteNull(name);
        else w.WriteString(name, value);
    }

    /// <summary>Lowercase hex SHA-256 of UTF-8 text, for <c>payload_sha256</c>.</summary>
    public static string Sha256Hex(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

}
