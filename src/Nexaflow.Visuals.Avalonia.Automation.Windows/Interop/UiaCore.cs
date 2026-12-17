using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Marshalling;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;

/// <summary>UIAutomationCore's provider side: handing a window's root out, raising events, and letting providers go.</summary>
internal static partial class UiaCore
{
    private const string Library = "UIAutomationCore.dll";

    /// <summary>The object id <c>WM_GETOBJECT</c> carries when UI Automation, rather than MSAA, asks a window for its root.</summary>
    public const int RootObjectId = -25;

    /// <summary>The first entry of a runtime id that UI Automation completes with the hosting window's own.</summary>
    public const int AppendRuntimeId = 3;

    [LibraryImport(Library)]
    public static partial nint UiaReturnRawElementProvider(nint hwnd, nint wParam, nint lParam, IRawElementProviderSimple? element);

    [LibraryImport(Library)]
    public static partial int UiaHostProviderFromHwnd(nint hwnd, out IRawElementProviderSimple? provider);

    [LibraryImport(Library)]
    public static partial int UiaRaiseAutomationEvent(IRawElementProviderSimple provider, int eventId);

    [LibraryImport(Library)]
    public static partial int UiaRaiseAutomationPropertyChangedEvent(
        IRawElementProviderSimple provider,
        int propertyId,
        [MarshalUsing(typeof(VariantMarshaller))] object? oldValue,
        [MarshalUsing(typeof(VariantMarshaller))] object? newValue);

    [LibraryImport(Library)]
    public static partial int UiaRaiseStructureChangedEvent(IRawElementProviderSimple provider, StructureChangeType change, int[]? runtimeId, int runtimeIdLength);

    [LibraryImport(Library)]
    public static partial int UiaDisconnectProvider(IRawElementProviderSimple provider);

    [LibraryImport(Library)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UiaClientsAreListening();

    [LibraryImport(Library)]
    public static partial int UiaGetReservedNotSupportedValue(out nint value);

    [LibraryImport(Library)]
    public static partial int UiaGetReservedMixedAttributeValue(out nint value);
}
