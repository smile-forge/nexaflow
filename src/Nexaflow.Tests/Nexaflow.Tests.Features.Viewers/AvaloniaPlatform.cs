using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Avalonia;
using Avalonia.Headless;

namespace Nexaflow.Tests.Features;

/// <summary>
/// Avalonia, for the features of this suite whose pages are drawn with it — the PDF reader paints its pages with Skia, through Avalonia's
/// text surface — started once for the assembly (<see cref="ViewersConfigIsolation"/>) as an app starts it once: headless, but drawing
/// with Skia, so faces are read and pages painted as the app paints them.
/// </summary>
public static class AvaloniaPlatform
{
    /// <summary>
    /// Starts Avalonia for the process, as the app does: its services are the process's, so a page painted on a thread of its own — the
    /// document's paper thread — finds them, which a headless test session, whose services hold only inside what it dispatches, would not.
    /// Its UI thread is a thread of its own that runs the dispatcher's loop, as the app's does, so a view-model driven from a test
    /// (<see cref="Images.ViewerUiThread"/>) is made and changed on the thread that owns the theme and the brushes it reads, while
    /// the test waits on it from another.
    /// </summary>
    public static void Start()
    {
        if (Application.Current is not null) return;
        using var started = new ManualResetEventSlim();
        Exception? failure = null;
        var ui = new Thread(() =>
        {
            try
            {
                ViewersAvaloniaApp.BuildAvaloniaApp().SetupWithoutStarting();
            }
            catch (Exception e)
            {
                failure = e;
                return;
            }
            finally
            {
                started.Set();
            }
            Avalonia.Threading.Dispatcher.UIThread.MainLoop(CancellationToken.None);
        }) { IsBackground = true, Name = "Avalonia UI" };
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        started.Wait();
        if (failure is not null) throw new InvalidOperationException("Avalonia could not be started for the suite.", failure);
    }

    /// <summary>
    /// <paramref name="picture"/>, an Avalonia bitmap, as a WPF one with the same pixels — for a test comparing what Avalonia painted with
    /// a picture WPF's imaging made, or reading it through WPF's pixel formats.
    /// </summary>
    public static BitmapSource ToWpf(Avalonia.Media.Imaging.Bitmap picture)
    {
        var size = picture.PixelSize;
        var stride = size.Width * 4;
        var pixels = new byte[stride * size.Height];
        var pinned = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            picture.CopyPixels(new PixelRect(size), pinned.AddrOfPinnedObject(), pixels.Length, stride);
        }
        finally
        {
            pinned.Free();
        }

        if (picture.Format == Avalonia.Platform.PixelFormats.Rgba8888)
            for (var at = 0; at < pixels.Length; at += 4) (pixels[at], pixels[at + 2]) = (pixels[at + 2], pixels[at]);

        // Avalonia paints premultiplied, as WPF's own drawing does.
        var wpf = BitmapSource.Create(size.Width, size.Height, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
        wpf.Freeze();
        return wpf;
    }

    /// <summary>A picture made of <paramref name="bgra"/>, blue, green, red and alpha row by row, as an Avalonia bitmap.</summary>
    public static Avalonia.Media.Imaging.Bitmap FromBgra(byte[] bgra, int width, int height)
    {
        var pinned = GCHandle.Alloc(bgra, GCHandleType.Pinned);
        try
        {
            return new Avalonia.Media.Imaging.Bitmap(Avalonia.Platform.PixelFormats.Bgra8888, Avalonia.Platform.AlphaFormat.Premul,
                pinned.AddrOfPinnedObject(), new PixelSize(width, height), new Vector(96, 96), width * 4);
        }
        finally
        {
            pinned.Free();
        }
    }
}

/// <summary>The application the suite's Avalonia session runs: nothing of its own, since nothing here is shown in a window.</summary>
public sealed class ViewersAvaloniaApp : Application
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<ViewersAvaloniaApp>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
