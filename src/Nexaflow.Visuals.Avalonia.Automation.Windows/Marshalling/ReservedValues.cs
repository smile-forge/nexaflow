using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Marshalling;

/// <summary>
/// UI Automation's two reserved values — "not supported" and "mixed" — which are objects of its own, told apart from any value
/// by identity. Each is fetched once and held for the process's life; a VARIANT carrying one holds a reference of its own.
/// </summary>
internal static class ReservedValues
{
    private static readonly Lazy<nint> NotSupportedObject = new(() => Fetch(Interop.UiaCore.UiaGetReservedNotSupportedValue));
    private static readonly Lazy<nint> MixedObject = new(() => Fetch(Interop.UiaCore.UiaGetReservedMixedAttributeValue));

    private delegate int Fetcher(out nint value);

    /// <summary>The reserved "not supported" object.</summary>
    public static nint NotSupported => NotSupportedObject.Value;

    /// <summary>The reserved "mixed attribute" object.</summary>
    public static nint Mixed => MixedObject.Value;

    /// <summary>A VARIANT carrying <paramref name="reserved"/>, with a reference of its own.</summary>
    public static ComVariant Carrying(nint reserved)
    {
        Marshal.AddRef(reserved);
        return ComVariant.CreateRaw(VarEnum.VT_UNKNOWN, reserved);
    }

    private static nint Fetch(Fetcher fetch)
    {
        Marshal.ThrowExceptionForHR(fetch(out var value));
        return value;
    }
}
