namespace AutoDev.Policy.Changesets;

/// <summary>One added or removed line of a diff, with its line number on its side.</summary>
public sealed record DiffLine(int Number, string Text);
