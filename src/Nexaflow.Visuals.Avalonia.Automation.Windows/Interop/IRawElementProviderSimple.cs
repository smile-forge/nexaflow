using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Marshalling;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;

/// <summary>How a provider stands to UI Automation: where it runs, and whether it overrides another's answers.</summary>
[Flags]
internal enum ProviderOptions
{
    ClientSideProvider = 0x1,
    ServerSideProvider = 0x2,
    NonClientAreaProvider = 0x4,
    OverrideProvider = 0x8,
    ProviderOwnsSetFocus = 0x10,
    UseComThreading = 0x20,
}

/// <summary>UI Automation's <c>IRawElementProviderSimple</c>: an element's properties and patterns, and the window hosting it.</summary>
[GeneratedComInterface]
[Guid("d6dd68d1-86fd-4332-8666-9abedea2d24c")]
internal partial interface IRawElementProviderSimple
{
    ProviderOptions GetProviderOptions();

    [return: MarshalAs(UnmanagedType.Interface)]
    object? GetPatternProvider(int patternId);

    [return: MarshalUsing(typeof(VariantMarshaller))]
    object? GetPropertyValue(int propertyId);

    IRawElementProviderSimple? GetHostRawElementProvider();
}
