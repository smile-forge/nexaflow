using Avalonia.Controls;
using Avalonia.Threading;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Bridge;

/// <summary>
/// The bridge installed on one window: the window bridged, and the hook that hands it to UI Automation. It comes apart once —
/// when the top level closes, or when its window is destroyed first — the hook taken off, every element let go, and whoever
/// installed it told.
/// </summary>
internal sealed class BridgeInstallation
{
    private readonly TopLevel _topLevel;
    private readonly BridgedWindow _window;
    private readonly Action _uninstalled;
    private WindowHook? _hook;

    private BridgeInstallation(TopLevel topLevel, BridgedWindow window, Action uninstalled)
    {
        _topLevel = topLevel;
        _window = window;
        _uninstalled = uninstalled;
    }

    /// <summary>Bridges <paramref name="topLevel"/> through <paramref name="hwnd"/>; <paramref name="uninstalled"/> is told when it comes apart.</summary>
    public static BridgeInstallation Open(TopLevel topLevel, nint hwnd, Action uninstalled)
    {
        var installation = new BridgeInstallation(topLevel, new BridgedWindow(topLevel, UiaCoreEvents.Instance, hwnd), uninstalled);
        installation._hook = WindowHook.Attach(hwnd, installation._window, installation.Uninstall);
        topLevel.Closed += installation.OnClosed;

        return installation;
    }

    private void OnClosed(object? sender, EventArgs e) => Uninstall();

    private void Uninstall()
    {
        Dispatcher.UIThread.VerifyAccess();
        if (_window.IsReleased) return;

        _topLevel.Closed -= OnClosed;
        _hook?.Detach();
        _window.Release();
        _uninstalled();
    }
}
