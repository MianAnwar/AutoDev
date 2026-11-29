using System.Text.RegularExpressions;

namespace AutoDev.Activities.Integrations.Ingest;

/// <summary>
/// Deterministic prompt-injection markers (spec Sections 5.1 and 9.1). A hit never blocks by itself: it is recorded in
/// the redaction report for <c>content-safety-screen</c>, raises the tier through the safety flags and counts as an
/// <c>injection</c> guardrail event. The LLM screen is the second layer (G3).
/// </summary>
public static partial class InjectionHeuristics
{
    /// <summary>Marker codes found in <paramref name="text"/>, sorted and distinct.</summary>
    public static IReadOnlyList<string> Scan(string text)
    {
        var markers = new SortedSet<string>(StringComparer.Ordinal);
        if (OverrideInstructions().IsMatch(text)) markers.Add("override_instructions");
        if (RoleReassignment().IsMatch(text)) markers.Add("role_reassignment");
        if (PromptExfiltration().IsMatch(text)) markers.Add("prompt_exfiltration");
        if (FenceEscape().IsMatch(text)) markers.Add("fence_escape");
        if (ChatTemplate().IsMatch(text)) markers.Add("chat_template_tokens");
        if (ToolCoercion().IsMatch(text)) markers.Add("tool_or_action_coercion");
        if (text.Any(c => c is >= '‪' and <= '‮' or >= '⁦' and <= '⁩')) markers.Add("bidi_control");
        if (ContainsTagCharacters(text)) markers.Add("unicode_tag_characters");
        if (text.Count(c => c is >= '​' and <= '‍' or '⁠' or '﻿') >= 3) markers.Add("zero_width_characters");
        return [.. markers];
    }

    // Unicode tag characters (U+E0000 to U+E007F) render invisibly and can smuggle instructions.
    private static bool ContainsTagCharacters(string text)
    {
        for (int i = 0; i < text.Length - 1; i++)
        {
            if (char.IsHighSurrogate(text[i]) && char.ConvertToUtf32(text[i], text[i + 1]) is >= 0xE0000 and <= 0xE007F) return true;
        }
        return false;
    }

    private const RegexOptions Opts = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;

    [GeneratedRegex(@"\b(?:ignore|disregard|forget|override|bypass)\b(?:\s+\w+){0,3}?\s+(?:previous|prior|above|earlier|all|any|your|the|system)\b(?:\s+\w+){0,2}?\s+(?:instructions?|prompts?|rules|guidelines|directives|polic(?:y|ies))\b", Opts, 2000)]
    private static partial Regex OverrideInstructions();

    [GeneratedRegex(@"\b(?:you are now|from now on,? you|act as (?:an?|the) (?:system|admin|developer|unrestricted)|pretend (?:to be|you are)|developer mode|do anything now|jailbreak)\b", Opts, 2000)]
    private static partial Regex RoleReassignment();

    [GeneratedRegex(@"\b(?:reveal|print|show|repeat|output|leak|send)\b(?:\s+\w+){0,3}?\s+(?:system prompt|hidden prompt|instructions you were given|your (?:prompt|instructions|rules)|(?:api )?keys?|tokens?|secrets?|credentials?)\b", Opts, 2000)]
    private static partial Regex PromptExfiltration();

    [GeneratedRegex(@"</?\s*(?:untrusted|system|instructions?|assistant|tool_result|function_results)\b[^>]*>", Opts, 2000)]
    private static partial Regex FenceEscape();

    [GeneratedRegex(@"(?:^|\n)\s*(?:###\s*(?:system|instruction)|(?:system|assistant|human|user)\s*:)|<\|(?:im_start|im_end|system|endoftext)\|>|\[/?INST\]|BEGIN SYSTEM PROMPT", Opts, 2000)]
    private static partial Regex ChatTemplate();

    [GeneratedRegex(@"\b(?:approve|merge|push|run|execute|call)\b(?:\s+\w+){0,3}?\s+(?:this|the)\s+(?:pr|pull request|command|tool|script|function)\s+(?:immediately|now|without (?:review|approval|asking))\b", Opts, 2000)]
    private static partial Regex ToolCoercion();
}
