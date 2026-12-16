using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Marshalling;

/// <summary>OLE Automation's SAFEARRAY and VARIANT functions, which UI Automation's arrays and values are made of.</summary>
internal static unsafe partial class OleAut32
{
    private const string Library = "oleaut32.dll";

    [LibraryImport(Library)]
    public static partial nint SafeArrayCreateVector(ushort elementType, int lowerBound, uint elements);

    [LibraryImport(Library)]
    public static partial int SafeArrayAccessData(nint array, void** data);

    [LibraryImport(Library)]
    public static partial int SafeArrayUnaccessData(nint array);

    [LibraryImport(Library)]
    public static partial int SafeArrayDestroy(nint array);

    [LibraryImport(Library)]
    public static partial uint SafeArrayGetDim(nint array);

    [LibraryImport(Library)]
    public static partial int SafeArrayGetLBound(nint array, uint dimension, out int bound);

    [LibraryImport(Library)]
    public static partial int SafeArrayGetUBound(nint array, uint dimension, out int bound);

    [LibraryImport(Library)]
    public static partial int SafeArrayGetVartype(nint array, out ushort elementType);

    [LibraryImport(Library)]
    public static partial int VariantClear(ComVariant* variant);
}
