using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media;
using Nexaflow.Icons;
using Nexaflow.Localization;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Icons;

namespace Nexaflow.Tests.Visuals.Avalonia.Icons;

/// <summary>
/// The controls that draw the shell's pictures and a cloud file's state: each takes the room its picture or marks need whatever
/// is shown, draws its glyph while no picture is in hand, and a cloud mark's tooltip names what is drawn — or shows nothing.
/// Each asks only where its window says, and draws what it is answered.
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
    public void AFileRow_AsksWhereItsWindowSays_AndDrawsWhatItIsAnswered() => AvaloniaSession.Run(() =>
    {
        var black = new byte[2 * 2 * 4];
        for (int alpha = 3; alpha < black.Length; alpha += 4) black[alpha] = 255;
        var icons  = new OneFileIcon(new ShellIconPixels(2, 2, black));
        var icon   = new FileIcon { Path = @"C:\notes\report.txt", IconSize = 32, Fallback = " " };
        var window = new Window { Content = icon, Background = Brushes.White, Width = 64, Height = 64 };
        ShellPictures.SetFileIcons(window, icons);
        window.Show();

        Assert.IsTrue(DarkPixels(window) > 0, "the picture the window's source answered was not drawn");
        Assert.AreEqual(@"C:\notes\report.txt", icons.Asked?.Path);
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
    public void ACloudMarksTooltip_NamesWhatItsProviderSaid_OverTheListing() => AvaloniaSession.Run(() =>
    {
        var icon   = new CloudStatusIcon { Path = @"C:\cloud\report.docx", Listed = CloudFileState.OnlineOnly };
        var window = new Window { Content = icon, Width = 64, Height = 64 };
        ShellPictures.SetCloudStatuses(window, new KnownStatus(new CloudFileStatus(CloudFileState.Error, CloudSharing.Shared)));
        window.Show();
        window.CaptureRenderedFrame()?.Dispose();
        var opening = new CancelRoutedEventArgs(ToolTip.ToolTipOpeningEvent, icon);

        icon.RaiseEvent(opening);

        Assert.AreEqual(Str.Get("Icons.CloudStatus.Error") + " · " + Str.Get("Icons.CloudStatus.Shared"), ToolTip.GetTip(icon));
        window.Close();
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

    /// <summary>A source with one picture in hand for every file, which remembers what it was last asked.</summary>
    private sealed class OneFileIcon(ShellIconPixels picture) : IShellFileIcons
    {
        public FileIconQuery? Asked { get; private set; }

        public ShellIconSize SizeFor(double pixels) => ShellIconSize.Large;

        public ShellIconLookup Request(FileIconQuery query, IAnswerThread thread, Action<ShellIconPixels> arrived)
        {
            Asked = query;
            return new(picture, null);
        }
    }

    /// <summary>A provider whose word on every file is already in hand.</summary>
    private sealed class KnownStatus(CloudFileStatus status) : IShellCloudStatuses
    {
        public CloudStatusLookup Request(CloudStatusQuery query, IAnswerThread thread, Action<CloudFileStatus> arrived) => new(status, null);
    }
}
