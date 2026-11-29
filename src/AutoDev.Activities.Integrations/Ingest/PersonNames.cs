namespace AutoDev.Activities.Integrations.Ingest;

/// <summary>
/// Decides how much of the text after a person-context keyword is a name (spec Section 6.4, review finding HYG-7). A name
/// is two or three parts. Title-case parts (<c>Maria Lopez</c>) are accepted after any keyword. Lower-case and upper-case
/// parts (<c>maria lopez</c>, <c>MARIA LOPEZ</c>) are accepted only after a strong keyword (<c>patient</c>, <c>pt.</c>, or
/// any keyword followed by a colon) and only when they are not common words, so prose and code such as
/// "patient portal login" or "member functions are" stay unmasked.
/// </summary>
public static class PersonNames
{
    /// <summary>True when names of any case may follow <paramref name="keyword"/> (the colon case is the caller's).</summary>
    public static bool AllowsAnyCase(string keyword) =>
        keyword.Equals("patient", StringComparison.OrdinalIgnoreCase) || keyword is "pt." or "Pt.";

    /// <summary>
    /// The length of the name at the start of <paramref name="candidate"/> (parts separated by one space, hyphen or
    /// apostrophe), or 0 when fewer than two parts are accepted.
    /// </summary>
    public static int AcceptedLength(ReadOnlySpan<char> candidate, bool anyCase)
    {
        int parts = 0, end = 0, i = 0;
        while (i < candidate.Length && parts < 3)
        {
            int j = i;
            while (j < candidate.Length && char.IsAsciiLetter(candidate[j])) j++;
            if (!Accepts(candidate[i..j], anyCase)) break;
            parts++;
            end = j;
            i = j + 1;
        }
        return parts >= 2 ? end : 0;
    }

    private static bool Accepts(ReadOnlySpan<char> part, bool anyCase)
    {
        if (part.Length < 2) return false;
        if (char.IsAsciiLetterUpper(part[0]) && IsAll(part[1..], char.IsAsciiLetterLower)) return true;
        return anyCase && (IsAll(part, char.IsAsciiLetterLower) || IsAll(part, char.IsAsciiLetterUpper)) && !CommonWords.Contains(part.ToString());
    }

    private static bool IsAll(ReadOnlySpan<char> part, Func<char, bool> test)
    {
        foreach (char c in part)
        {
            if (!test(c)) return false;
        }
        return true;
    }

    // Words that follow "patient" or a "name:" label in ordinary prose and code, never a name of the case's people.
    private static readonly HashSet<string> CommonWords = new(StringComparer.OrdinalIgnoreCase)
    {
        // Articles, pronouns, prepositions, conjunctions and auxiliaries.
        "a", "an", "the", "and", "or", "but", "nor", "so", "yet", "of", "in", "on", "at", "to", "for", "from", "by", "with", "without",
        "within", "into", "onto", "over", "under", "after", "before", "during", "since", "until", "via", "per", "as", "than", "then",
        "that", "this", "these", "those", "there", "here", "who", "whom", "whose", "which", "what", "when", "where", "why", "how",
        "is", "are", "was", "were", "be", "been", "being", "am", "has", "have", "had", "do", "does", "did", "done", "can", "could",
        "will", "would", "shall", "should", "may", "might", "must", "not", "no", "yes", "all", "any", "some", "each", "every", "both",
        "either", "neither", "other", "another", "such", "same", "own", "only", "also", "just", "still", "even", "again", "already",
        "always", "never", "now", "very", "too", "more", "most", "less", "least", "much", "many", "few", "it", "its", "he", "him",
        "his", "she", "her", "hers", "they", "them", "their", "we", "us", "our", "you", "your", "me", "my", "if", "because",
        "while", "about", "above", "below", "between", "through", "up", "down", "out", "off", "against", "among", "around", "near",
        "next", "new", "old", "first", "last", "none", "null", "true", "false",
        // Verbs that follow a subject.
        "get", "gets", "got", "set", "sets", "see", "sees", "saw", "seen", "say", "says", "said", "call", "calls", "called",
        "report", "reports", "reported", "admitted", "discharged", "transferred", "moved", "need", "needs", "needed", "want",
        "wants", "wanted", "ask", "asks", "asked", "go", "goes", "went", "come", "comes", "came", "left", "leave", "leaves",
        "take", "takes", "took", "taken", "make", "makes", "made", "give", "gives", "gave", "given", "show", "shows", "showed",
        "shown", "appear", "appears", "appeared", "look", "looks", "looked", "fail", "fails", "failed", "failing", "work", "works",
        "worked", "use", "uses", "used", "using", "receive", "receives", "received", "require", "requires", "required", "include",
        "includes", "included", "contain", "contains", "match", "matches", "matched", "load", "loads", "loaded", "return",
        "returns", "returned", "cannot",
        // Nouns that "patient", "member" or "name:" qualify in clinical, staffing and code text.
        "portal", "record", "records", "data", "id", "ids", "identifier", "identifiers", "info", "information", "detail", "details",
        "profile", "profiles", "list", "lists", "name", "names", "number", "numbers", "chart", "charts", "care", "safety",
        "satisfaction", "experience", "census", "volume", "volumes", "acuity", "ratio", "ratios", "population", "matching",
        "assignment", "assignments", "transport", "education", "monitoring", "monitor", "monitors", "alarm", "alarms", "alert",
        "alerts", "flow", "flows", "intake", "encounter", "encounters", "visit", "visits", "room", "rooms", "bed", "beds", "unit",
        "units", "floor", "field", "fields", "table", "tables", "form", "forms", "page", "pages", "view", "views", "screen",
        "screens", "search", "lookup", "model", "models", "entity", "entities", "service", "services", "api", "apis", "endpoint",
        "file", "files", "export", "exports", "import", "imports", "status", "type", "types", "count", "counts", "history", "note",
        "notes", "account", "accounts", "login", "logins", "access", "request", "requests", "facing", "side", "level", "levels",
        "class", "object", "objects", "value", "values", "string", "int", "bool", "property", "properties", "function",
        "functions", "method", "methods", "variable", "variables", "memory", "size", "key", "keys", "mode", "column", "columns",
        "row", "rows", "header", "headers", "label", "labels", "test", "tests", "case", "cases", "event", "events", "message",
        "messages", "queue", "job", "jobs", "task", "tasks", "user", "users", "mrn", "dob", "ssn", "age", "sex", "gender",
        "address", "phone", "email", "schedule", "schedules", "shift", "shifts", "nurse", "nurses", "doctor", "doctors",
        "family", "families", "group", "groups", "team", "teams", "app", "apps", "system", "systems", "feed", "feeds", "summary",
        "summaries",
    };
}
