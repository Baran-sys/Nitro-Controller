using System;
using System.Linq;
using System.Management;
using System.Runtime.Versioning;

namespace NitroController.Core.Hardware;

/// <summary>
/// Shared WMI method parameter discovery & invocation helper used across Acer WMI services
/// (GamingFunction, APGeAction, BatteryControl), eliminating repeated MOF reflection loops.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class AcerWmiTransport
{
    public static string FindInputParameterName(ManagementBaseObject inParams, string fallback)
    {
        foreach (var prop in inParams.Properties.Cast<PropertyData>())
        {
            if (!prop.Name.StartsWith("__", StringComparison.Ordinal))
                return prop.Name;
        }
        return fallback;
    }

    public static string FindOutputParameterName(ManagementBaseObject outParams, string fallback)
    {
        foreach (var prop in outParams.Properties.Cast<PropertyData>())
        {
            if (prop.Name != "ReturnValue" && !prop.Name.StartsWith("__", StringComparison.Ordinal))
                return prop.Name;
        }
        return fallback;
    }

    public static object ConvertInputForCimType(PropertyData prop, ulong input) => prop.Type switch
    {
        CimType.UInt32 => Convert.ToUInt32(input),
        CimType.UInt16 => Convert.ToUInt16(input),
        CimType.SInt32 => Convert.ToInt32(input),
        CimType.SInt64 => Convert.ToInt64(input),
        CimType.UInt64 => Convert.ToUInt64(input),
        _ => input
    };
}
