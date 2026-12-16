using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Bridge;

[assembly: SupportedOSPlatform("windows")]

namespace Nexaflow.Visuals.Avalonia.Automation.Windows;

/// <summary>
/// Puts a window's UI Automation in Nexaflow's hands. Once installed, the window's <c>WM_GETOBJECT</c> for the UI Automation
/// root is answered here rather than by Avalonia: UI Automation reads the window's automation peers — the same public tree
/// Avalonia's bridge reads — through this library's providers, so every control keeps every property, pattern and event it had,
/// and a peer that supplies a <see cref="Text.ITextPatternProvider"/> is read as text a range at a time, as a screen reader
/// reads a document.
///
/// <para>
/// <strong>Once per window, for the window's life.</strong> Installing twice is installing once. The bridge lets go of the
/// window when it closes — the window procedure handed back, UI Automation told the window's elements are gone — so nothing
/// has to be undone by hand.
/// </para>
/// </summary>
public static class AutomationBridge
{
    private static readonly ConditionalWeakTable<TopLevel, BridgeInstallation> Installed = new();

    /// <summary>
    /// Answers UI Automation for <paramref name="topLevel"/> from now until it closes. Called on the UI thread, with the window
    /// already made — a Win32 window, whose handle Avalonia gives out (<see cref="TopLevel.TryGetPlatformHandle"/>).
    /// </summary>
    /// <exception cref="PlatformNotSupportedException">The top level is not a Win32 window, so has no window procedure to answer from.</exception>
    public static void Install(TopLevel topLevel)
    {
        ArgumentNullException.ThrowIfNull(topLevel);
        Dispatcher.UIThread.VerifyAccess();

        if (Installed.TryGetValue(topLevel, out _)) return;

        if (topLevel.TryGetPlatformHandle() is not { HandleDescriptor: "HWND", Handle: var hwnd } || hwnd == 0)
            throw new PlatformNotSupportedException("UI Automation is answered for a Win32 window, and this top level has none.");

        Installed.Add(topLevel, BridgeInstallation.Open(topLevel, hwnd, () => Installed.Remove(topLevel)));
    }

    /// <summary>Whether <paramref name="topLevel"/> has the bridge — installed, and not yet closed.</summary>
    public static bool IsInstalled(TopLevel topLevel)
    {
        ArgumentNullException.ThrowIfNull(topLevel);
        return Installed.TryGetValue(topLevel, out _);
    }

    private static int _following;

    /// <summary>
    /// Answers UI Automation for every Win32 top level of the app from now on — its windows, and the popups its menus, flyouts and
    /// drop-downs open in — each as it is first shown, so the whole app is read one way. Called once, on the UI thread, as the app
    /// starts and before its first window; calling it again changes nothing. A top level with no Win32 window — the headless
    /// platform's — is left to Avalonia's own bridge.
    /// </summary>
    public static void FollowEveryTopLevel()
    {
        Dispatcher.UIThread.VerifyAccess();
        if (Interlocked.Exchange(ref _following, 1) == 1) return;

        Control.LoadedEvent.AddClassHandler(typeof(TopLevel), (sender, _) =>
        {
            if (sender is TopLevel topLevel && topLevel.TryGetPlatformHandle() is { HandleDescriptor: "HWND", Handle: not 0 }) Install(topLevel);
        }, RoutingStrategies.Direct, handledEventsToo: true);
    }
}
