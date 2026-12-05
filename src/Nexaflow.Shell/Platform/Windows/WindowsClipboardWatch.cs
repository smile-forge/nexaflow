using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Threading;

namespace Nexaflow.Shell.Platform.Windows;

/// <summary>
/// Hears every clipboard change Windows announces: a clipboard-format listener on a message-only window of its own, made on the UI
/// thread, whose messages that thread's loop delivers.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsClipboardWatch : IClipboardWatch
{
    private const uint WM_CLIPBOARDUPDATE = 0x031D;
    private static readonly IntPtr HWND_MESSAGE = new(-3);
    private const string ClassName = "NexaflowShellClipboardWatch";

    private static ushort _atom;

    private readonly WndProc _proc;
    private IntPtr _hwnd;

    public event EventHandler? Changed;

    public WindowsClipboardWatch()
    {
        _proc = OnMessage;
        var instance = GetModuleHandle(null);
        if (_atom == 0)
        {
            var cls = new WNDCLASSEX
            {
                cbSize        = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                lpfnWndProc   = Marshal.GetFunctionPointerForDelegate<WndProc>(DefaultProc),
                hInstance     = instance,
                lpszClassName = ClassName,
            };
            _atom = RegisterClassEx(ref cls);
        }

        _hwnd = CreateWindowEx(0, ClassName, ClassName, 0, 0, 0, 0, 0, HWND_MESSAGE, IntPtr.Zero, instance, IntPtr.Zero);
        if (_hwnd == IntPtr.Zero) return;

        SetWindowLongPtr(_hwnd, GWLP_WNDPROC, Marshal.GetFunctionPointerForDelegate(_proc));
        AddClipboardFormatListener(_hwnd);
    }

    public void Dispose()
    {
        if (_hwnd == IntPtr.Zero) return;
        RemoveClipboardFormatListener(_hwnd);
        DestroyWindow(_hwnd);
        _hwnd = IntPtr.Zero;
    }

    private IntPtr OnMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (message == WM_CLIPBOARDUPDATE)
            Dispatcher.UIThread.Post(() => Changed?.Invoke(this, EventArgs.Empty), DispatcherPriority.Normal);
        return DefWindowProc(hwnd, message, wParam, lParam);
    }

    // The class's own procedure, until the instance's is set over it: every window starts with its class's.
    private static readonly WndProc DefaultProc = DefWindowProc;

    // ── P/Invoke ──────────────────────────────────────────────────────────

    private const int GWLP_WNDPROC = -4;

    private delegate IntPtr WndProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint   cbSize;
        public uint   style;
        public IntPtr lpfnWndProc;
        public int    cbClsExtra;
        public int    cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WNDCLASSEX cls);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(int exStyle, string className, string windowName, int style, int x, int y, int width,
                                                int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DefWindowProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? module);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
}
