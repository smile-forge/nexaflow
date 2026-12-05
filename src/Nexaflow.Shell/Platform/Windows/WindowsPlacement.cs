using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

using static Nexaflow.Shell.Platform.Windows.Win32;
using SessionRect = Nexaflow.Session.Models.PixelRect;

namespace Nexaflow.Shell.Platform.Windows;

/// <summary>
/// Keeps one window's <see cref="PlacementIntent"/> current from the window's messages, and does what it decides: opens the
/// window at a saved placement, and puts it back on its monitor once the displays return it. Made with the window, whose native
/// window Avalonia creates as it is constructed, so it is installed before the window is first shown.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsPlacement : IWindowPlacement
{
    private const uint WM_WINDOWPOSCHANGED = 0x0047;
    private const uint WM_DISPLAYCHANGE    = 0x007E;
    private const uint WM_SYSCOMMAND       = 0x0112;
    private const uint WM_POWERBROADCAST   = 0x0218;
    private const uint WM_ENTERSIZEMOVE    = 0x0231;
    private const uint WM_EXITSIZEMOVE     = 0x0232;

    private const int SC_MINIMIZE = 0xF020;
    private const int SC_MAXIMIZE = 0xF030;
    private const int SC_RESTORE  = 0xF120;

    private const int PBT_APMSUSPEND          = 0x0004;
    private const int PBT_APMRESUMESUSPEND    = 0x0007;
    private const int PBT_APMRESUMEAUTOMATIC  = 0x0012;
    private const int PBT_POWERSETTINGCHANGE  = 0x8013;
    private const uint DisplayOff             = 0;
    private const uint DisplayOn              = 1;
    private const int DEVICE_NOTIFY_WINDOW_HANDLE = 0;

    private const int SW_SHOWNORMAL          = 1;
    private const int SW_SHOWMINIMIZED       = 2;
    private const int SW_SHOWMAXIMIZED       = 3;
    private const int SW_SHOWNOACTIVATE      = 4;
    private const int SW_SHOWMINNOACTIVE     = 7;
    private const int WPF_RESTORETOMAXIMIZED = 0x0002;

    private static readonly Guid GUID_CONSOLE_DISPLAY_STATE = new("6FE69556-704A-47A0-8F24-C28D936FDA47");

    private readonly Window _window;
    private readonly WindowsMonitors _monitors;
    private readonly PlacementIntent _intent = new();
    private readonly Win32Properties.CustomWndProcHookCallback _hook;

    private IntPtr _hwnd;
    private IntPtr _displayStateNotification;

    private bool _inSizeMove;                  // a drag or resize: read once, when it ends
    private WindowPlacement? _sizeMoveStart;
    private bool _commandRunning;              // a min / max / restore command, until the dispatcher is idle again
    private bool _applying;                    // our own placement
    private bool _settleQueued;

    internal WindowsPlacement(Window window, WindowsMonitors monitors)
    {
        _window   = window;
        _monitors = monitors;
        _hook     = WndProc;
        _hwnd     = HandleOf(window);

        Win32Properties.AddWndProcHookCallback(window, _hook);

        // Display off/on reaches only windows that ask for it. Registering delivers the current state at once, which settles
        // nothing that is not in transition.
        var displayState = GUID_CONSOLE_DISPLAY_STATE;
        if (_hwnd != IntPtr.Zero)
            _displayStateNotification = RegisterPowerSettingNotification(_hwnd, ref displayState, DEVICE_NOTIFY_WINDOW_HANDLE);

        window.Closed += (_, _) =>
        {
            Win32Properties.RemoveWndProcHookCallback(window, _hook);
            if (_displayStateNotification != IntPtr.Zero) UnregisterPowerSettingNotification(_displayStateNotification);
            _displayStateNotification = IntPtr.Zero;
            _hwnd = IntPtr.Zero;
        };
    }

    public WindowPlacement? Intended => _intent.Intended;

    public void OpenAt(WindowPlacement placement) => PrepareUnshown(_intent.Open(placement, _monitors.Read()), maximize: true);

    public void SizeUnseenAt(WindowPlacement placement)
    {
        var fitted = placement.FitTo(_monitors.Read(), out _);
        var shown  = fitted.Maximized
            ? fitted.Monitor.WorkArea
            : fitted.Normal.Offset(fitted.Monitor.WorkArea.Left - fitted.Monitor.Bounds.Left,
                                   fitted.Monitor.WorkArea.Top  - fitted.Monitor.Bounds.Top);
        SizeUnshown(shown, fitted.Monitor);
    }

    public void ShowAt(WindowPlacement placement)
    {
        if (_hwnd == IntPtr.Zero) return;
        Apply(_intent.Open(placement, _monitors.Read()), opening: true);
    }

    // ── Before the window is first shown ─────────────────────────────────

    /// <summary>
    /// Sizes and places a window not yet shown where <paramref name="placement"/> opens it. Avalonia sizes a window to its own
    /// <see cref="Layoutable.Width"/> and <see cref="Layoutable.Height"/> as it shows it, in device-independent units of its client
    /// area, so the placement — the window's frame in screen pixels — is set through those, less the frame the window system draws
    /// round the client area; a maximised placement opens maximised over that restore rectangle.
    /// </summary>
    private void PrepareUnshown(WindowPlacement placement, bool maximize)
    {
        var frame = placement.Normal.Offset(placement.Monitor.WorkArea.Left - placement.Monitor.Bounds.Left,
                                            placement.Monitor.WorkArea.Top  - placement.Monitor.Bounds.Top);
        SizeUnshown(frame, placement.Monitor);
        if (maximize && placement.Maximized) _window.WindowState = WindowState.Maximized;
    }

    private void SizeUnshown(SessionRect frame, MonitorArea monitor)
    {
        var scaling = ScalingOf(monitor);
        var (borderX, borderY) = FrameBorder();

        _window.WindowStartupLocation = WindowStartupLocation.Manual;
        _window.Position = new PixelPoint(frame.Left, frame.Top);
        _window.Width    = Math.Max(1, frame.Width  - borderX) / scaling;
        _window.Height   = Math.Max(1, frame.Height - borderY) / scaling;
    }

    /// <summary>How much wider and taller the window's frame is than its client area, in pixels.</summary>
    private (int X, int Y) FrameBorder()
    {
        if (_hwnd == IntPtr.Zero || !GetWindowRect(_hwnd, out var window) || !GetClientRect(_hwnd, out var client)) return (0, 0);
        return (Math.Max(0, (window.Right - window.Left) - (client.Right - client.Left)),
                Math.Max(0, (window.Bottom - window.Top) - (client.Bottom - client.Top)));
    }

    private double ScalingOf(MonitorArea monitor)
    {
        var bounds = new Avalonia.PixelRect(monitor.Bounds.Left, monitor.Bounds.Top, monitor.Bounds.Width, monitor.Bounds.Height);
        return _window.Screens.ScreenFromBounds(bounds)?.Scaling ?? 1.0;
    }

    // ── What the window is told ──────────────────────────────────────────

    private IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        _hwnd = hwnd;
        switch (msg)
        {
            case WM_ENTERSIZEMOVE:
                _inSizeMove    = true;
                _sizeMoveStart = ReadLive(_monitors.Read());
                break;

            case WM_EXITSIZEMOVE:
                ObserveSizeMoveEnd();
                break;

            // The caption buttons, a caption double-click and the system menu all arrive as a command; what it moves happens
            // before the dispatcher is next idle.
            case WM_SYSCOMMAND when (wParam.ToInt64() & 0xFFF0) is SC_MINIMIZE or SC_MAXIMIZE or SC_RESTORE:
                if (!_commandRunning)
                {
                    _commandRunning = true;
                    Dispatcher.UIThread.Post(() => _commandRunning = false, DispatcherPriority.Background);
                }
                break;

            case WM_WINDOWPOSCHANGED when !_inSizeMove && !_applying:
                Observe(byUser: _commandRunning);
                break;

            case WM_DISPLAYCHANGE:
                _monitors.Forget();
                _intent.TopologyChanging();
                QueueSettle();
                break;

            case WM_POWERBROADCAST:
                OnPowerBroadcast(wParam.ToInt32(), lParam);
                break;
        }
        return IntPtr.Zero;
    }

    private void OnPowerBroadcast(int kind, IntPtr lParam)
    {
        switch (kind)
        {
            case PBT_APMSUSPEND:
                _intent.TopologyChanging();
                break;

            case PBT_APMRESUMEAUTOMATIC:
            case PBT_APMRESUMESUSPEND:
                _monitors.Forget();
                QueueSettle();
                break;

            case PBT_POWERSETTINGCHANGE:
                var setting = Marshal.PtrToStructure<POWERBROADCAST_SETTING>(lParam);
                if (setting.PowerSetting != GUID_CONSOLE_DISPLAY_STATE) break;
                if (setting.Data == DisplayOff) _intent.TopologyChanging();
                else if (setting.Data == DisplayOn) QueueSettle();
                break;
        }
    }

    // A press on the caption enters the move loop without moving anything; only a drag or resize that changed the placement is
    // the user placing the window.
    private void ObserveSizeMoveEnd()
    {
        var start = _sizeMoveStart;
        _inSizeMove    = false;
        _sizeMoveStart = null;

        var attached = _monitors.Read();
        if (ReadLive(attached) is { } live)
            _intent.Observed(live, attached, byUser: start is null || !live.SamePlaceAs(start));
    }

    private void Observe(bool byUser)
    {
        var attached = _monitors.Read();
        if (ReadLive(attached) is { } live) _intent.Observed(live, attached, byUser);
    }

    // The monitors are read once the burst of display messages has been handled, not on each one.
    private void QueueSettle()
    {
        if (_settleQueued) return;
        _settleQueued = true;
        Dispatcher.UIThread.Post(Settle, DispatcherPriority.Background);
    }

    private void Settle()
    {
        _settleQueued = false;
        if (_hwnd == IntPtr.Zero) return;

        var attached = _monitors.Read();
        if (_intent.TopologySettled(attached, ReadLive(attached)) is { } back)
            Apply(back, opening: false);
    }

    private WindowPlacement? ReadLive(IReadOnlyList<MonitorArea> attached)
    {
        if (_hwnd == IntPtr.Zero) return null;

        var native = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (!GetWindowPlacement(_hwnd, ref native)) return null;
        if (WindowsMonitors.Of(_hwnd, attached) is not { } monitor) return null;

        SessionRect? shown = GetWindowRect(_hwnd, out var rect) ? ToPixelRect(rect) : null;
        return FromNative(native.showCmd, native.flags, ToPixelRect(native.rcNormalPosition), shown, monitor);
    }

    // Opening shows the window as it will be shown anyway. Putting it back after a display change never activates it, and
    // leaves a minimised window minimised with its restore placement corrected.
    private void Apply(WindowPlacement placement, bool opening)
    {
        var native = new WINDOWPLACEMENT
        {
            length           = Marshal.SizeOf<WINDOWPLACEMENT>(),
            ptMinPosition    = new POINT { X = -1, Y = -1 },
            ptMaxPosition    = new POINT { X = -1, Y = -1 },
            rcNormalPosition = new RECT
            {
                Left = placement.Normal.Left, Top = placement.Normal.Top,
                Right = placement.Normal.Right, Bottom = placement.Normal.Bottom,
            },
        };

        if (!opening && IsIconic(_hwnd))
        {
            native.showCmd = SW_SHOWMINNOACTIVE;
            native.flags   = placement.Maximized ? WPF_RESTORETOMAXIMIZED : 0;
        }
        else if (placement.Maximized)
            native.showCmd = SW_SHOWMAXIMIZED;
        else
            native.showCmd = opening ? SW_SHOWNORMAL : SW_SHOWNOACTIVATE;

        _applying = true;
        try { SetWindowPlacement(_hwnd, ref native); }
        finally { _applying = false; }
    }

    /// <summary>
    /// The placement a window's <c>WINDOWPLACEMENT</c> describes, on <paramref name="monitor"/>. <paramref name="shown"/> is the
    /// window's live rectangle in screen pixels, used only in the normal state: a window snapped to half a monitor shows a
    /// different rectangle from its restore one, and the one it shows is where the user put it.
    /// </summary>
    internal static WindowPlacement FromNative(int showCmd, int flags, SessionRect normalPosition, SessionRect? shown, MonitorArea monitor)
    {
        bool maximized = showCmd == SW_SHOWMAXIMIZED
                      || (showCmd == SW_SHOWMINIMIZED && (flags & WPF_RESTORETOMAXIMIZED) != 0);
        bool normalState = showCmd is not (SW_SHOWMINIMIZED or SW_SHOWMAXIMIZED);

        var normal = normalState && shown is { IsEmpty: false } live
            ? live.Offset(-(monitor.WorkArea.Left - monitor.Bounds.Left), -(monitor.WorkArea.Top - monitor.Bounds.Top))
            : normalPosition;
        return new WindowPlacement(normal, maximized, monitor);
    }

    // ── P/Invoke ──────────────────────────────────────────────────────────

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPLACEMENT
    {
        public int   length;
        public int   flags;
        public int   showCmd;
        public POINT ptMinPosition;
        public POINT ptMaxPosition;
        public RECT  rcNormalPosition;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POWERBROADCAST_SETTING
    {
        public Guid PowerSetting;
        public uint DataLength;
        public uint Data;
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowPlacement(IntPtr hwnd, ref WINDOWPLACEMENT placement);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPlacement(IntPtr hwnd, ref WINDOWPLACEMENT placement);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hwnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr RegisterPowerSettingNotification(IntPtr recipient, ref Guid powerSetting, int flags);

    [DllImport("user32.dll")]
    private static extern bool UnregisterPowerSettingNotification(IntPtr handle);
}
