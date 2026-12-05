using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Visuals.Text.Painting;

namespace Nexaflow.Tests.TextParity;

/// <summary>The WPF library's side: its medium and painter, on an STA thread running a WPF dispatcher of its own.</summary>
internal sealed class WpfSide : Side
{
    private readonly Thread _thread;
    private readonly Dispatcher _dispatcher;

    public WpfSide()
    {
        using var started = new ManualResetEventSlim();
        Dispatcher? dispatcher = null;

        _thread = new Thread(() =>
        {
            dispatcher = Dispatcher.CurrentDispatcher;
            started.Set();
            Dispatcher.Run();
        })
        { IsBackground = true, Name = "WPF side" };

        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        started.Wait();
        _dispatcher = dispatcher!;
    }

    public override string Name => "WPF";

    /// <summary>The thread's dispatcher, for a window shown on it.</summary>
    public Dispatcher Dispatcher => _dispatcher;

    public override Task<T> RunAsync<T>(Func<T> work) => _dispatcher.InvokeAsync(work).Task;

    protected override ILayoutMedium Medium => WpfMedium.OnThisThread;

    protected override LayoutStyle Style(bool paper) => paper ? WpfStyles.Light : WpfStyles.Dark;

    protected override byte[] Painted(LayoutPiece piece, int width, int height, LayoutInk ink, LayoutColor ground)
    {
        var groundBrush = new SolidColorBrush(Color.FromArgb(ground.A, ground.R, ground.G, ground.B));
        groundBrush.Freeze();

        var picture = WpfPainter.Painted(piece, new Rect(0, 0, width, height), 1, ink.Brush(), groundBrush)
                      ?? throw new InvalidOperationException("nothing was painted");

        var pixels = new byte[width * height * 4];
        picture.CopyPixels(pixels, width * 4, 0);

        return pixels;
    }

    public override Task<byte[]> PngAsync(byte[] pixels, int width, int height) => RunAsync(() =>
    {
        var picture = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, width * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(picture));

        using var bytes = new MemoryStream();
        encoder.Save(bytes);
        return bytes.ToArray();
    });

    public override void Dispose() => _dispatcher.InvokeShutdown();
}
