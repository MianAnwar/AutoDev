using System.Diagnostics.CodeAnalysis;
using AutoDev.Contracts;

namespace AutoDev.Dispatcher.Relay;

/// <summary>Reads the case ID from an AutoDev branch <c>autodev/{caseId}/v{planVersion}</c> (spec Sections 8.6 and 10.4).</summary>
public static class AutoDevBranch
{
    /// <summary>True when <paramref name="headRef"/> is an AutoDev branch.</summary>
    public static bool TryParseCaseId(string? headRef, [NotNullWhen(true)] out string? caseId)
    {
        caseId = null;
        string[] parts = headRef?.Split('/') ?? [];
        if (parts.Length != 3 || parts[0] != "autodev" || !Identifiers.IsCaseId(parts[1]) || parts[2].Length < 2 || parts[2][0] != 'v'
            || !parts[2][1..].All(char.IsAsciiDigit))
            return false;
        caseId = parts[1];
        return true;
    }
}
