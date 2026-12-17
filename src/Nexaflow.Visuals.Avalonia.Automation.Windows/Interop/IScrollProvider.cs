using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;

/// <summary>
/// UI Automation's <c>IScrollProvider</c>: a pane that scrolls. The amounts are UI Automation's <c>ScrollAmount</c>, whose values
/// Avalonia's <c>ScrollAmount</c> shares.
/// </summary>
[GeneratedComInterface]
[Guid("b38b8077-1fc3-42a5-8cae-d40c2215055a")]
internal partial interface IScrollProvider
{
    void Scroll(int horizontalAmount, int verticalAmount);

    void SetScrollPercent(double horizontalPercent, double verticalPercent);

    double GetHorizontalScrollPercent();

    double GetVerticalScrollPercent();

    double GetHorizontalViewSize();

    double GetVerticalViewSize();

    [return: MarshalAs(UnmanagedType.Bool)]
    bool GetHorizontallyScrollable();

    [return: MarshalAs(UnmanagedType.Bool)]
    bool GetVerticallyScrollable();
}
