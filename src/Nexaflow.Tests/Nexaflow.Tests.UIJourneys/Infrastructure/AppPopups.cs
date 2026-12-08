using System.Runtime.InteropServices;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Exceptions;

namespace Nexaflow.Tests.UIJourneys.Infrastructure;

/// <summary>
/// The popups an app has open — its menus, flyouts, context menus and drop-downs. Each opens in a window of its own, owned by
/// the window it drops from, and each toolkit shows that window to UI Automation its own way: WPF's is a window of class
/// <c>Popup</c>, listed among the children of the window owning it; Avalonia's is a <c>PopupRoot</c> that is no control element,
/// so UI Automation's control view leaves it out and lists what it holds among the owning window's children instead — a context
/// menu as a Menu, a flyout's presenter as a List — where no one shape says "popup". What both toolkits give alike is the window
/// itself, so the popups are found by their window handles and each is read through UI Automation from its handle.
/// </summary>
internal static class AppPopups
{
    /// <summary>What UI Automation calls a popup's window: WPF's and Avalonia's.</summary>
    private static readonly string[] PopupClassNames = ["Popup", "PopupRoot"];

    private delegate bool WindowVisitor(IntPtr window, IntPtr state);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(WindowVisitor visit, IntPtr state);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    /// <summary>
    /// The popups <paramref name="processId"/> has open now: its visible top-level windows that UI Automation calls a popup's. A
    /// popup closing while it is read is left out.
    /// </summary>
    public static IReadOnlyList<AutomationElement> Open(AutomationBase automation, int processId)
    {
        var popups = new List<AutomationElement>();
        foreach (var window in VisibleWindowsOf(processId))
        {
            try
            {
                var element = automation.FromHandle(window);
                if (PopupClassNames.Contains(element.Properties.ClassName.ValueOrDefault, StringComparer.Ordinal)) popups.Add(element);
            }
            catch (COMException) { }
            catch (ElementNotAvailableException) { }
        }
        return popups;
    }

    /// <summary>The visible top-level windows of <paramref name="processId"/> — a popup is one, owned by the window it drops from.</summary>
    private static List<IntPtr> VisibleWindowsOf(int processId)
    {
        var windows = new List<IntPtr>();
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out var owner);
            if (owner == (uint)processId && IsWindowVisible(window)) windows.Add(window);
            return true;
        }, IntPtr.Zero);
        return windows;
    }
}
