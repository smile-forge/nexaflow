using System.Runtime.InteropServices;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia;
using Avalonia.Headless;

namespace Nexaflow.Tests.Features;

/// <summary>
/// Avalonia, for the features of this suite whose pages are drawn with it — the PDF reader paints its pages with Skia, through Avalonia's
/// text surface — started once for the assembly (<see cref="ViewersSuiteSetup"/>) as an app starts it once: headless, but drawing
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

                // Made here, as the app's first window makes it: Avalonia makes its font manager when it is first asked for and holds nobody off
                // meanwhile, so two tests asking at once each make one, and the faces made known to the one let go of are found by no test after.
                _ = Avalonia.Media.FontManager.Current;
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
