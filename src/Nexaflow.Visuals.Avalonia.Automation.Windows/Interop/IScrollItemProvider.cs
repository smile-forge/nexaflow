using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;

/// <summary>UI Automation's <c>IScrollItemProvider</c>: an element its pane scrolls to.</summary>
[GeneratedComInterface]
[Guid("2360c714-4bf1-4b26-ba65-9b21316127eb")]
internal partial interface IScrollItemProvider
{
    void ScrollIntoView();
}
