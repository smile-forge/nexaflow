using System.Runtime.InteropServices;
using System.Runtime.Versioning;

using Nexaflow.Visuals.Avalonia.Common.Input;

namespace Nexaflow.Shell.Platform.Windows;

/// <summary>Input and motion as the user has Windows set them: the wheel's lines, "Show animations in Windows", and the buttons held.</summary>
[SupportedOSPlatform("windows")]
internal sealed partial class WindowsSystemInput : ISystemInput
{
    private const uint SpiGetWheelScrollLines = 0x0068, SpiGetClientAreaAnimation = 0x1042, WheelPageScroll = uint.MaxValue;
    private const int LeftButtonKey = 0x01, RightButtonKey = 0x02, ButtonsSwapped = 23;   // VK_LBUTTON, VK_RBUTTON, SM_SWAPBUTTON

    public int WheelScrollLines
    {
        get
        {
            uint lines = 3;
            return !SystemParametersInfo(SpiGetWheelScrollLines, 0, ref lines, 0) ? 3 : lines == WheelPageScroll ? -1 : (int)lines;
        }
    }

    public bool AnimatesChanges
    {
        get
        {
            uint on = 1;
            return !SystemParametersInfo(SpiGetClientAreaAnimation, 0, ref on, 0) || on != 0;
        }
    }

    /// <summary>Windows answers for the physical buttons, so with them swapped the one the user knows as the right is the left.</summary>
    public bool IsRightButtonHeld
        => (GetAsyncKeyState(GetSystemMetrics(ButtonsSwapped) != 0 ? LeftButtonKey : RightButtonKey) & 0x8000) != 0;

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SystemParametersInfo(uint action, uint parameter, ref uint value, uint update);

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int key);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);
}
