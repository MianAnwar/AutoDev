using System.Text.RegularExpressions;

namespace AutoDev.Activities.Integrations.Ingest;

/// <summary>
/// Finds forwarded emails, quoted replies (<c>&gt;</c> lines) and pasted code or log fences. When PHI is inside such a
/// block the whole block stays in <c>restricted</c> and the clean text gets only a structural description (spec Section 6.4).
/// </summary>
public static partial class QuotedBlocks
{
    /// <summary>The blocks in <paramref name="text"/>, in order, without overlaps.</summary>
    public static IReadOnlyList<QuotedBlock> Find(string text)
    {
        var blocks = new List<QuotedBlock>();
        Match forward = ForwardHeader().Match(text);
        if (forward.Success)
        {
            // A forwarded or original message runs to the end of the text.
            blocks.Add(Block("forwarded-email", text, forward.Index, text.Length));
        }
        foreach (Match fence in CodeFence().Matches(text))
        {
            if (!Overlaps(blocks, fence.Index, fence.Index + fence.Length)) blocks.Add(Block("pasted-code", text, fence.Index, fence.Index + fence.Length));
        }
        foreach (Match quote in QuotedLines().Matches(text))
        {
            if (!Overlaps(blocks, quote.Index, quote.Index + quote.Length)) blocks.Add(Block("quoted-reply", text, quote.Index, quote.Index + quote.Length));
        }
        return blocks.OrderBy(b => b.Start).ToList();
    }

    private static QuotedBlock Block(string kind, string text, int start, int end) =>
        new(kind, start, end - start, text.AsSpan(start, end - start).Count('\n') + 1);

    private static bool Overlaps(List<QuotedBlock> blocks, int start, int end) => blocks.Any(b => start < b.End && b.Start < end);

    [GeneratedRegex(@"(?im)^[ \t]*(?:-{2,}[ \t]*(?:Forwarded message|Original Message)[ \t]*-{2,}|Begin forwarded message:|From:[^\n]+\n(?:[^\n]*\n)?(?:Sent|Date):)", RegexOptions.CultureInvariant, 2000)]
    private static partial Regex ForwardHeader();

    [GeneratedRegex(@"```[\s\S]*?(?:```|$)", RegexOptions.CultureInvariant, 2000)]
    private static partial Regex CodeFence();

    [GeneratedRegex(@"(?m)(?:^[ \t]*(?:>|&gt;)[^\n]*(?:\n|$))+", RegexOptions.CultureInvariant, 2000)]
    private static partial Regex QuotedLines();
}
