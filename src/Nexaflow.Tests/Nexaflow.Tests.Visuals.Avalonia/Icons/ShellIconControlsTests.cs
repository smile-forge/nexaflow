using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media;
using Nexaflow.Icons;
using Nexaflow.IO.Common.Cloud;
using Nexaflow.Localization;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Icons;

namespace Nexaflow.Tests.Visuals.Avalonia.Icons;

/// <summary>
/// The controls that draw the shell's pictures and a cloud file's state: each takes the room its picture or marks need whatever
/// is shown, draws its glyph while no picture is in hand, and a cloud mark's tooltip names what is drawn — or shows nothing.
/// </summary>
[TestClass]
[NoCoverage("Nexaflow.Visuals.Avalonia.Icons has no node in the product tree")]
public class ShellIconControlsTests
{
    [TestMethod]
    public void AFileRow_TakesItsIconsRoom() => AvaloniaSession.Run(() =>
    {
        var icon = new FileIcon { IconSize = 24 };
        icon.Measure(Size.Infinity);

        Assert.AreEqual(new Size(24, 24), icon.DesiredSize);
    });

    [TestMethod]
    public void AFileRowWithNoPath_DrawsItsGlyph() => AvaloniaSession.Run(() =>
    {
        var icon = new FileIcon { IconSize = 32, Fallback = "X", Foreground = Brushes.Black };
        var window = new Window { Content = icon, Background = Brushes.White, Width = 64, Height = 64 };
        window.Show();

        Assert.IsTrue(DarkPixels(window) > 0, "nothing was drawn while the row had no picture");
        window.Close();
    });

    [TestMethod]
    public void AResourceIcon_TakesThePicturesRoom_WhicheverItShows() => AvaloniaSession.Run(() =>
    {
        var icon = new ResourceIcon { Icon = IconRef.Emoji("."), FontSize = 30 };
        icon.Measure(Size.Infinity);

        Assert.IsGreaterThanOrEqualTo(30, icon.DesiredSize.Width);
        Assert.IsGreaterThanOrEqualTo(30, icon.DesiredSize.Height);
    });

    [TestMethod]
    public void AResourceIconWithNoPicture_DrawsItsGlyph() => AvaloniaSession.Run(() =>
    {
        var icon = new ResourceIcon { Icon = IconCatalog.All(IconSet.FluentFilled)[0].Icon, FontSize = 32, Foreground = Brushes.Black };
        var window = new Window { Content = icon, Background = Brushes.White, Width = 64, Height = 64 };
        window.Show();

        Assert.IsTrue(DarkPixels(window) > 0, "the Fluent glyph was not drawn");
        window.Close();
    });

    [TestMethod]
    public void ACloudRow_TakesRoomForBothMarks() => AvaloniaSession.Run(() =>
    {
        var icon = new CloudStatusIcon { GlyphSize = 10 };
        icon.Measure(Size.Infinity);

        Assert.AreEqual(new Size(22, 10), icon.DesiredSize);
    });

    [TestMethod]
    public void ACloudMarksTooltip_NamesWhatTheListingSaid() => AvaloniaSession.Run(() =>
    {
        var icon = new CloudStatusIcon { Listed = CloudFileState.OnlineOnly };
        var opening = new CancelRoutedEventArgs(ToolTip.ToolTipOpeningEvent, icon);

        icon.RaiseEvent(opening);

        Assert.IsFalse(opening.Cancel);
        Assert.AreEqual(Str.Get("Icons.CloudStatus.OnlineOnly"), ToolTip.GetTip(icon));
    });

    [TestMethod]
    public void ACloudRowWithNothingToSay_ShowsNoTooltip() => AvaloniaSession.Run(() =>
    {
        var icon = new CloudStatusIcon();
        var opening = new CancelRoutedEventArgs(ToolTip.ToolTipOpeningEvent, icon);

        icon.RaiseEvent(opening);

        Assert.IsTrue(opening.Cancel);
    });

    /// <summary>How many pixels of the window's last frame are darker than mid-grey.</summary>
    private static int DarkPixels(Window window)
    {
        using var frame = window.CaptureRenderedFrame()!;
        using var locked = frame.Lock();
        var bytes = new byte[locked.RowBytes * locked.Size.Height];
        Marshal.Copy(locked.Address, bytes, 0, bytes.Length);

        int dark = 0;
        for (int y = 0; y < locked.Size.Height; y++)
            for (int x = 0; x < locked.Size.Width; x++)
            {
                int at = y * locked.RowBytes + x * 4;
                if (bytes[at] + bytes[at + 1] + bytes[at + 2] < 3 * 128) dark++;
            }
        return dark;
    }
}
