using AutoDev.Contracts.Activities;

namespace AutoDev.Policy.Changesets;

/// <summary>
/// Trojan-source checks on changed lines (spec Section 5.3): bidi controls (U+202A to U+202E, U+2066 to U+2069,
/// U+200E, U+200F), invisible characters (U+200B to U+200D, U+FEFF) and identifiers that mix scripts.
/// </summary>
public static class UnicodeScanner
{
    /// <summary>The violation codes found in <paramref name="line"/>.</summary>
    public static IEnumerable<string> Scan(string line)
    {
        bool bidi = false, invisible = false;
        foreach (char c in line)
        {
            if (c is >= '‪' and <= '‮' or >= '⁦' and <= '⁩' or '‎' or '‏') bidi = true;
            else if (c is >= '​' and <= '‍' or '﻿') invisible = true;
        }
        if (bidi) yield return ChangesetViolationCodes.BidiUnicode;
        if (invisible) yield return ChangesetViolationCodes.InvisibleUnicode;
        if (HasMixedScriptIdentifier(line)) yield return ChangesetViolationCodes.MixedScriptIdentifier;
    }

    /// <summary>True when one identifier mixes letters of two scripts (for example Latin and Cyrillic).</summary>
    public static bool HasMixedScriptIdentifier(string line)
    {
        Script? first = null;
        foreach (char c in line)
        {
            if (!(char.IsLetterOrDigit(c) || c == '_'))
            {
                first = null;
                continue;
            }
            if (!char.IsLetter(c)) continue;
            Script script = ScriptOf(c);
            if (first is null) first = script;
            else if (first != script) return true;
        }
        return false;
    }

    private enum Script { Latin, Greek, Cyrillic, Armenian, Other }

    private static Script ScriptOf(char c) => c switch
    {
        <= 'ɏ' or >= 'Ḁ' and <= 'ỿ' => Script.Latin,
        >= 'Ͱ' and <= 'Ͽ' or >= 'ἀ' and <= '῿' => Script.Greek,
        >= 'Ѐ' and <= 'ԯ' => Script.Cyrillic,
        >= '԰' and <= '֏' => Script.Armenian,
        _ => Script.Other,
    };
}
