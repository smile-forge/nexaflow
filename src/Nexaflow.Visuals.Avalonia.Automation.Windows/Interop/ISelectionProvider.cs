using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Marshalling;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;

/// <summary>UI Automation's <c>ISelectionProvider</c>: a container whose items are picked out.</summary>
[GeneratedComInterface]
[Guid("fb8b03af-3bdf-48d4-bd36-1a65793be168")]
internal partial interface ISelectionProvider
{
    [return: MarshalUsing(typeof(SafeArrayMarshaller<IRawElementProviderSimple>))]
    IRawElementProviderSimple[] GetSelection();

    [return: MarshalAs(UnmanagedType.Bool)]
    bool GetCanSelectMultiple();

    [return: MarshalAs(UnmanagedType.Bool)]
    bool GetIsSelectionRequired();
}
