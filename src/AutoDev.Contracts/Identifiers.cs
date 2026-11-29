using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AutoDev.Contracts.Model;

namespace AutoDev.Contracts;

/// <summary>
/// Correlation identifiers (spec Section 7.1). Every builder is pure: workflows pass <c>Workflow.UtcNow</c> and
/// <c>Workflow.NewGuid()</c> as entropy, activities pass the clock and random bytes.
/// </summary>
public static partial class Identifiers
{
    private const string Crockford = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>The case ID <c>AD-{yyyy}-{seq:D6}</c>, for example <c>AD-2026-004211</c>.</summary>
    public static string CaseId(int year, long sequence)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(year, 2000);
        ArgumentOutOfRangeException.ThrowIfLessThan(sequence, 1);
        return $"AD-{year:D4}-{sequence:D6}";
    }

    /// <summary>True for <c>AD-yyyy-nnnnnn</c> (six or more digits).</summary>
    public static bool IsCaseId(string? value) => value is not null && CaseIdPattern().IsMatch(value);

    /// <summary>Returns <paramref name="caseId"/> or throws when it is not a case ID.</summary>
    public static string RequireCaseId(string caseId) =>
        IsCaseId(caseId) ? caseId : throw new ArgumentException("Not a case ID (AD-yyyy-nnnnnn)", nameof(caseId));

    /// <summary>A ULID from a timestamp and 10 bytes of randomness (Crockford base32, 26 characters).</summary>
    public static string Ulid(DateTimeOffset time, ReadOnlySpan<byte> randomness)
    {
        if (randomness.Length < 10) throw new ArgumentException("Need 10 bytes of randomness", nameof(randomness));
        long ms = time.ToUnixTimeMilliseconds();
        if (ms < 0 || ms > 0xFFFF_FFFF_FFFF) throw new ArgumentOutOfRangeException(nameof(time));
        Span<byte> bytes = stackalloc byte[16];
        for (int i = 0; i < 6; i++) bytes[i] = (byte)(ms >> (8 * (5 - i)));
        randomness[..10].CopyTo(bytes[6..]);

        // 128 bits as 26 base32 digits: the first digit carries the top 3 bits.
        UInt128 value = 0;
        foreach (byte b in bytes) value = (value << 8) | b;
        Span<char> chars = stackalloc char[26];
        for (int i = 25; i >= 0; i--)
        {
            chars[i] = Crockford[(int)(value & 31)];
            value >>= 5;
        }
        return new string(chars);
    }

    /// <summary>A ULID whose randomness comes from <paramref name="entropy"/> (use <c>Workflow.NewGuid()</c> in workflows).</summary>
    public static string Ulid(DateTimeOffset time, Guid entropy)
    {
        Span<byte> bytes = stackalloc byte[16];
        entropy.TryWriteBytes(bytes);
        return Ulid(time, bytes[..10]);
    }

    /// <summary><c>art_{ULID}</c>.</summary>
    public static string ArtifactId(DateTimeOffset time, Guid entropy) => "art_" + Ulid(time, entropy);

    /// <summary><c>ar_{ULID}</c>: keys transcripts, checkpoints, ledger tool events and the <c>sandboxd</c> token.</summary>
    public static string AgentRunId(DateTimeOffset time, Guid entropy) => "ar_" + Ulid(time, entropy);

    /// <summary>
    /// <c>gen_ai.conversation.id</c> = <c>{caseId}/{phase}/{attemptLabel}/{step-or-agent}</c>. It is exported in every
    /// content mode, so it never contains personal data.
    /// </summary>
    public static string ConversationId(string caseId, PhaseKind phase, string attemptLabel, string stepOrAgent) =>
        $"{RequireCaseId(caseId)}/{phase.Slug()}/{attemptLabel}/{stepOrAgent}";

    /// <summary>
    /// The log and metric actor <c>idHash</c>: HMAC-SHA256 of the Entra object ID (lowercase hex). The raw object ID
    /// appears only in the ledger and in <c>gate.decision</c>.
    /// </summary>
    public static string ActorIdHash(ReadOnlySpan<byte> key, string entraOid) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(entraOid)));

    [GeneratedRegex("^AD-[0-9]{4}-[0-9]{6,}$", RegexOptions.CultureInvariant)]
    private static partial Regex CaseIdPattern();
}
