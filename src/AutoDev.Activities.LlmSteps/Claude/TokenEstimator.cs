namespace AutoDev.Activities.LlmSteps.Claude;

/// <summary>
/// A conservative local token estimate used for caps and reservations before a call (spec Sections 5.3, 10.3 and
/// 10.10): one token per 3 characters, which over-counts typical English and code, plus a fixed request overhead.
/// The ledger and caps are corrected from <c>Usage</c> after the call.
/// </summary>
public static class TokenEstimator
{
    /// <summary>Per-request framing overhead.</summary>
    public const int RequestOverheadTokens = 64;

    /// <summary>The estimate for <paramref name="characters"/> characters of prompt text.</summary>
    public static long FromCharacters(long characters) => RequestOverheadTokens + (characters + 2) / 3;
}
