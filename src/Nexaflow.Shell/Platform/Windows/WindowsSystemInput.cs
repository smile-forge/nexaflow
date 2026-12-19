using System.Runtime.InteropServices;
using System.Runtime.Versioning;

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Win32.Input;
using Nexaflow.Visuals.Avalonia.Common.Input;

namespace Nexaflow.Shell.Platform.Windows;

/// <summary>Input and motion as the user has Windows set them: the wheel's lines, "Show animations in Windows", the buttons and the
/// modifier keys held, and a virtual-key code named by Avalonia's own Windows key table.</summary>
[SupportedOSPlatform("windows")]
internal sealed partial class WindowsSystemInput : ISystemInput
{
    private const uint SpiGetWheelScrollLines = 0x0068, SpiGetClientAreaAnimation = 0x1042, WheelPageScroll = uint.MaxValue;
    private const int LeftButtonKey = 0x01, RightButtonKey = 0x02, ButtonsSwapped = 23;   // VK_LBUTTON, VK_RBUTTON, SM_SWAPBUTTON
    private const int ShiftKey = 0x10, ControlKey = 0x11, AltKey = 0x12, LeftWindowsKey = 0x5B, RightWindowsKey = 0x5C;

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

    /// <summary>
    /// The keyboard as this thread's input has it, so while a key's message is handled the modifiers are those held with that key —
    /// as the WebView2 documentation reads them for a key its browser hands over, which reports none of its own.
    /// </summary>
    public KeyModifiers HeldModifiers
        => (IsDown(ShiftKey) ? KeyModifiers.Shift : KeyModifiers.None)
         | (IsDown(ControlKey) ? KeyModifiers.Control : KeyModifiers.None)
         | (IsDown(AltKey) ? KeyModifiers.Alt : KeyModifiers.None)
         | (IsDown(LeftWindowsKey) || IsDown(RightWindowsKey) ? KeyModifiers.Meta : KeyModifiers.None);

    /// <summary>A virtual-key code, with the key data (the message's lParam) that tells the keypad's keys and the right-hand ones apart.</summary>
    public Key KeyFromNativeCode(int nativeKey, int keyData) => KeyInterop.KeyFromVirtualKey(nativeKey, keyData);

    /// <summary>The window's own handle takes the keyboard focus, from whichever child window — a browser's — held it.</summary>
    public void TakeKeyboardBack(TopLevel window)
    {
        if (window.TryGetPlatformHandle()?.Handle is { } handle && handle != 0) SetFocus(handle);
    }

    private static bool IsDown(int key) => (GetKeyState(key) & 0x8000) != 0;

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SystemParametersInfo(uint action, uint parameter, ref uint value, uint update);

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int key);

    [LibraryImport("user32.dll")]
    private static partial short GetKeyState(int key);

    [LibraryImport("user32.dll")]
    private static partial nint SetFocus(nint window);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);
}
