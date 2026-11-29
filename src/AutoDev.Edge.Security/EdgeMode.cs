using AutoDev.Data;
using Microsoft.Extensions.Configuration;

namespace AutoDev.Edge.Security;

/// <summary>Reads <c>AutoDev:Mode</c> (<c>Local</c> | <c>Production</c>; default Local) for the edge services, as AutoDev.Data does.</summary>
public static class EdgeMode
{
    /// <summary>True in Production; throws on an unknown mode.</summary>
    public static bool IsProduction(IConfiguration config)
    {
        string mode = config["AutoDev:Mode"] ?? AutoDevModes.Local;
        if (string.Equals(mode, AutoDevModes.Production, StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(mode, AutoDevModes.Local, StringComparison.OrdinalIgnoreCase)) return false;
        throw new InvalidOperationException($"AutoDev:Mode must be {AutoDevModes.Local} or {AutoDevModes.Production}");
    }
}
