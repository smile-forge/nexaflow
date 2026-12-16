using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;

/// <summary>
/// UI Automation's <c>IToggleProvider</c>: an element turned on and off. The state is UI Automation's <c>ToggleState</c>, whose
/// values Avalonia's <c>ToggleState</c> shares.
/// </summary>
[GeneratedComInterface]
[Guid("56d00bd0-c4f4-433c-a836-1a52a57e0892")]
internal partial interface IToggleProvider
{
    void Toggle();

    int GetToggleState();
}
