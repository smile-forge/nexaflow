using Nexaflow.Session.Models;
using Nexaflow.Shell.Platform.Windows;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Shell.Platform;

/// <summary>
/// What a window's <c>WINDOWPLACEMENT</c> reads as: a maximised window, and one minimised from maximised, are maximised, any other
/// minimised one is normal at its restore rectangle; and a window snapped to part of its monitor is placed where it shows, in the
/// work-area coordinates a placement is kept in. How a saved placement is fitted to the monitors attached now is the session's
/// (<c>WindowPlacement.FitTo</c>).
/// </summary>
[TestClass]
[CoversNode("win-cux-placement-restore")]
public class WindowsPlacementTests
{
    // The SW_* show commands and the WPF_RESTORETOMAXIMIZED flag, as user32 reports them.
    private const int ShowNormal = 1, ShowMinimized = 2, ShowMaximized = 3, RestoreToMaximized = 0x0002;

    // A taskbar along the top: workspace coordinates are 40px above screen coordinates on this monitor.
    private static readonly MonitorArea TopTaskbar =
        new("laptop", new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 40, 1920, 1080), IsPrimary: true);

    private static readonly PixelRect Restore   = new(100, 100, 1100, 800);
    private static readonly PixelRect Iconified = new(-32000, -32000, -31840, -31972);

    [TestMethod]
    public void Maximised_AndMinimisedFromMaximised_AreMaximised_AnyOtherMinimisedIsNormal()
    {
        var maximized     = WindowsPlacement.FromNative(ShowMaximized, 0, Restore, null, TopTaskbar);
        var restoresToMax = WindowsPlacement.FromNative(ShowMinimized, RestoreToMaximized, Restore, Iconified, TopTaskbar);
        var minimized     = WindowsPlacement.FromNative(ShowMinimized, 0, Restore, Iconified, TopTaskbar);

        Assert.IsTrue(maximized.Maximized);
        Assert.IsTrue(restoresToMax.Maximized);
        Assert.IsFalse(minimized.Maximized);
        Assert.AreEqual(Restore, minimized.Normal, "a minimised window's own rectangle is never its placement");
    }

    [TestMethod]
    public void ASnappedWindow_IsPlacedWhereItShows_InWorkspaceCoordinates()
    {
        // Snapped to the left half below the top taskbar: on screen (0,40)-(960,1080), its restore rectangle elsewhere.
        var snapped = WindowsPlacement.FromNative(ShowNormal, 0, Restore, new PixelRect(0, 40, 960, 1080), TopTaskbar);

        Assert.AreEqual(new PixelRect(0, 0, 960, 1040), snapped.Normal);
        Assert.IsFalse(snapped.Maximized);
    }
}
