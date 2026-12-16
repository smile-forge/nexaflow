using System.Runtime.InteropServices;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;

/// <summary>The window functions the bridge needs: a window procedure subclassed and handed back, a parent, and focus.</summary>
internal static unsafe partial class WindowApi
{
    /// <summary><c>WM_GETOBJECT</c>: an accessibility client asking the window for an object.</summary>
    public const uint GetObjectMessage = 0x003D;

    /// <summary><c>WM_NCDESTROY</c>: the last message a window receives.</summary>
    public const uint NonClientDestroyMessage = 0x0082;

    /// <summary><c>GA_PARENT</c>: a window's parent, never its owner.</summary>
    public const uint ParentAncestor = 1;

    [LibraryImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetWindowSubclass(nint hwnd, delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nuint, nuint, nint> procedure, nuint id, nuint referenceData);

    [LibraryImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool RemoveWindowSubclass(nint hwnd, delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nuint, nuint, nint> procedure, nuint id);

    [LibraryImport("comctl32.dll")]
    public static partial nint DefSubclassProc(nint hwnd, uint message, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    public static partial nint GetAncestor(nint hwnd, uint flags);

    [LibraryImport("user32.dll")]
    public static partial nint SetFocus(nint hwnd);
}
