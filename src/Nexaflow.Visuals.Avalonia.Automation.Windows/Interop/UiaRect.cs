using System.Runtime.InteropServices;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;

/// <summary>UI Automation's <c>UiaRect</c>: a rectangle on the screen, in physical pixels.</summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly struct UiaRect(double left, double top, double width, double height)
{
    public readonly double Left = left;
    public readonly double Top = top;
    public readonly double Width = width;
    public readonly double Height = height;
}
