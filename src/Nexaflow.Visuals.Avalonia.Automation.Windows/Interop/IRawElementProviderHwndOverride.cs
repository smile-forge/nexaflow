using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;

/// <summary>UI Automation's <c>IRawElementProviderHwndOverride</c>: a tree that answers for a child window inside it.</summary>
[GeneratedComInterface]
[Guid("1d5df27c-8947-4425-b8d9-79787bb460b8")]
internal partial interface IRawElementProviderHwndOverride
{
    IRawElementProviderSimple? GetOverrideProviderForHwnd(nint hwnd);
}
