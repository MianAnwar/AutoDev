using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using AutoDev.Contracts;

namespace AutoDev.Portal.Actions;

/// <summary>Portal URLs for gate workflow IDs (<c>case/{caseId}/gate/{n}</c> to <c>/cases/{caseId}/gates/{n}</c>).</summary>
public static class GateRoutes
{
    /// <summary>The gate page.</summary>
    public static string Page(string caseId, int gateNumber) => $"/cases/{Uri.EscapeDataString(caseId)}/gates/{gateNumber}";

    /// <summary>The page of a gate workflow ID; false when it is not one.</summary>
    public static bool TryPage(string? gateWorkflowId, [NotNullWhen(true)] out string? page)
    {
        page = null;
        if (!WorkflowIds.TryParseCaseId(gateWorkflowId, out string? caseId)) return false;
        string prefix = WorkflowIds.Case(caseId) + "/gate/";
        if (!gateWorkflowId!.StartsWith(prefix, StringComparison.Ordinal)
            || !int.TryParse(gateWorkflowId[prefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out int number) || number < 1)
            return false;
        page = Page(caseId, number);
        return true;
    }
}
