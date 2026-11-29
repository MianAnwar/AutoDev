namespace AutoDev.Contracts;

/// <summary>A GitHub repository, <c>owner/name</c>.</summary>
public sealed record RepoId(string Owner, string Name)
{
    /// <summary><c>owner/name</c>.</summary>
    public string FullName() => $"{Owner}/{Name}";

    /// <summary>Parses <c>owner/name</c>; throws on anything else.</summary>
    public static RepoId Parse(string fullName)
    {
        string[] parts = fullName.Split('/');
        if (parts.Length != 2 || parts[0].Length == 0 || parts[1].Length == 0)
            throw new FormatException("Expected owner/name");
        return new RepoId(parts[0], parts[1]);
    }
}
