namespace AutoDev.Edge.Security.Inbox;

/// <summary>
/// Thread commands recognised after the @AutoDev mention (spec Section 8.5). Text is inspected, never stored: only the
/// command word goes into <c>AutoDev.Data.Inbox.InboxRouting.Command</c>.
/// </summary>
public static class ChatCommands
{
    public const string New = "new";
    public const string Human = "human";
    public const string Cancel = "cancel";
    public const string Reopen = "reopen";

    private static readonly string[] All = [New, Human, Cancel, Reopen];

    /// <summary>
    /// The command word that follows the first mention token (Slack <c>&lt;@U...&gt;</c>, Teams <c>&lt;at&gt;...&lt;/at&gt;</c>),
    /// or null when the message is not a command.
    /// </summary>
    public static string? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string rest = text;
        int slack = rest.IndexOf('>', StringComparison.Ordinal);
        int teams = rest.IndexOf("</at>", StringComparison.OrdinalIgnoreCase);
        if (teams >= 0) rest = rest[(teams + 5)..];
        else if (rest.TrimStart().StartsWith("<@", StringComparison.Ordinal) && slack >= 0) rest = rest[(slack + 1)..];
        string word = rest.TrimStart().Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        return All.FirstOrDefault(c => string.Equals(c, word.Trim().TrimEnd('.', '!', '?'), StringComparison.OrdinalIgnoreCase));
    }
}
