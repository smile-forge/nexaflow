using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Bridge;

/// <summary>
/// The bridge's place in a window's procedure: a subclass (<c>SetWindowSubclass</c>) ahead of Avalonia's own, which answers
/// UI Automation's request for the root with the bridged window's root element and passes every other message on untouched.
/// It comes off when asked, or when the window is destroyed — whichever is first — and tells its owner the window is gone.
/// </summary>
internal sealed unsafe class WindowHook
{
    /// <summary>The subclass's id: comctl32 tells subclasses of one window apart by procedure and id together.</summary>
    private const nuint SubclassId = 0x4E46_5541;

    private readonly nint _hwnd;
    private readonly BridgedWindow _window;
    private readonly Action _destroyed;
    private GCHandle _self;

    private WindowHook(nint hwnd, BridgedWindow window, Action destroyed)
    {
        _hwnd = hwnd;
        _window = window;
        _destroyed = destroyed;
    }

    /// <summary>
    /// Puts <paramref name="window"/>'s root in <paramref name="hwnd"/>'s procedure, on the window's own thread.
    /// <paramref name="destroyed"/> is told when the window is destroyed with the hook still on.
    /// </summary>
    public static WindowHook Attach(nint hwnd, BridgedWindow window, Action destroyed)
    {
        var hook = new WindowHook(hwnd, window, destroyed);
        hook._self = GCHandle.Alloc(hook);

        if (!WindowApi.SetWindowSubclass(hwnd, &Procedure, SubclassId, (nuint)GCHandle.ToIntPtr(hook._self)))
        {
            hook._self.Free();
            throw new Win32Exception("The window's procedure could not be subclassed.");
        }

        return hook;
    }

    /// <summary>Whether the hook is still in the window's procedure.</summary>
    public bool IsAttached => _self.IsAllocated;

    /// <summary>
    /// Takes the hook out of the window's procedure and tells UI Automation to let go of everything it was handed for the window.
    /// On the window's thread; once.
    /// </summary>
    public void Detach()
    {
        if (!_self.IsAllocated) return;

        WindowApi.RemoveWindowSubclass(_hwnd, &Procedure, SubclassId);
        UiaCore.UiaReturnRawElementProvider(_hwnd, 0, 0, null);
        _self.Free();
    }

    private nint AnswerRoot(nint hwnd, nint wParam, nint lParam) =>
        _window.IsReleased
            ? WindowApi.DefSubclassProc(hwnd, WindowApi.GetObjectMessage, wParam, lParam)
            : UiaCore.UiaReturnRawElementProvider(hwnd, wParam, lParam, _window.Root);

    /// <summary>
    /// The subclass procedure. Nothing may leave it as an exception — it returns into the window manager — so a root that could
    /// not be handed out leaves the message to the procedure beneath, as though the bridge were not there.
    /// </summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint Procedure(nint hwnd, uint message, nint wParam, nint lParam, nuint id, nuint referenceData)
    {
        var hook = (WindowHook)GCHandle.FromIntPtr((nint)referenceData).Target!;

        // WM_GETOBJECT's object id is a 32-bit LONG, however wide lParam is.
        if (message == WindowApi.GetObjectMessage && unchecked((int)lParam) == UiaCore.RootObjectId)
        {
            try
            {
                return hook.AnswerRoot(hwnd, wParam, lParam);
            }
            catch (Exception)
            {
                return WindowApi.DefSubclassProc(hwnd, message, wParam, lParam);
            }
        }

        if (message == WindowApi.NonClientDestroyMessage)
        {
            var result = WindowApi.DefSubclassProc(hwnd, message, wParam, lParam);
            hook.Detach();
            hook._destroyed();
            return result;
        }

        return WindowApi.DefSubclassProc(hwnd, message, wParam, lParam);
    }
}
