namespace AutoDev.Activities.Integrations.Ingest;

/// <summary>Check-digit algorithms used to confirm numeric identifiers (fewer false positives on code and IDs).</summary>
public static class Checksums
{
    /// <summary>True when the digits of <paramref name="value"/> (other characters ignored) pass the Luhn check.</summary>
    public static bool Luhn(ReadOnlySpan<char> value)
    {
        int sum = 0, count = 0;
        bool doubleIt = false;
        for (int i = value.Length - 1; i >= 0; i--)
        {
            char c = value[i];
            if (c is < '0' or > '9') continue;
            int d = c - '0';
            if (doubleIt && (d *= 2) > 9) d -= 9;
            sum += d;
            doubleIt = !doubleIt;
            count++;
        }
        return count > 1 && sum % 10 == 0;
    }

    /// <summary>
    /// The NPI check: a 10-digit number starting with 1 or 2 whose Luhn check, computed with the card-issuer prefix
    /// <c>80840</c>, passes (CMS NPI standard).
    /// </summary>
    public static bool Npi(ReadOnlySpan<char> digits) =>
        digits.Length == 10 && digits[0] is '1' or '2' && IsAllDigits(digits) && Luhn(string.Concat("80840", digits));

    private static bool IsAllDigits(ReadOnlySpan<char> value)
    {
        foreach (char c in value)
        {
            if (c is < '0' or > '9') return false;
        }
        return true;
    }
}
