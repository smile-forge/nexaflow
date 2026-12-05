using Avalonia.Controls;

namespace Nexaflow.Shell.Platform;

/// <summary>
/// The monitors attached now, each with the stable <see cref="MonitorArea.Id"/> a window placement is saved against, and where the
/// pointer is on them. Avalonia's screens carry no id that survives a display change or a reboot, nor the pointer's position
/// outside a window, which is what a tab torn off over the desktop opens at.
/// </summary>
public interface IMonitors
{
    /// <summary>Every attached monitor, in screen pixels.</summary>
    IReadOnlyList<MonitorArea> Read();

    /// <summary>The displays changed: a monitor now at a position another held must not keep its id.</summary>
    void Forget();

    /// <summary>The monitor in <paramref name="attached"/> that <paramref name="window"/> is on — for a minimised window, the one
    /// it restores to; null when the window's monitor is not among them.</summary>
    MonitorArea? Of(Window window, IReadOnlyList<MonitorArea> attached);

    /// <summary>Where the pointer is now, in screen pixels.</summary>
    (int X, int Y) Pointer();
}
