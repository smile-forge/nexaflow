using System.Runtime.InteropServices;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;

/// <summary>
/// UI Automation's <c>UiaPoint</c>: a point on the screen, in physical pixels. Passed by value where the IDL passes it — as a
/// struct, not as two doubles, since a 16-byte struct travels by reference on x64.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly struct UiaPoint(double x, double y)
{
    public readonly double X = x;
    public readonly double Y = y;
}
