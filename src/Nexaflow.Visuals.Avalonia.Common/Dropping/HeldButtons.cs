using System.Runtime.InteropServices;

namespace Nexaflow.Visuals.Avalonia.Common.Dropping;

/// <summary>
/// The mouse buttons held, asked of Windows. A drag's own event says which keys are down but not which button drags — the
/// platform reports it, and the event drops it — and a drag with the right button asks what to do with what it carries.
/// </summary>
internal static class HeldButtons
{
    private const int LeftButtonKey = 0x01, RightButtonKey = 0x02, ButtonsSwapped = 23;   // VK_LBUTTON, VK_RBUTTON, SM_SWAPBUTTON

    /// <summary>
    /// Whether the button the user knows as the right one is down. Windows answers for the physical buttons, so with them
    /// swapped that is the left.
    /// </summary>
    public static bool Right() => (GetAsyncKeyState(GetSystemMetrics(ButtonsSwapped) != 0 ? LeftButtonKey : RightButtonKey) & 0x8000) != 0;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);
}
