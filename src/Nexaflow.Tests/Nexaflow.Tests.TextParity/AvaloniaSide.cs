using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Media.Imaging;
using Avalonia.Themes.Simple;
using Avalonia.Threading;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.TextParity;

/// <summary>
/// The Avalonia library's side: its medium and painter, on the thread Avalonia was started on — Windows' own platform, drawing with
/// Skia, as the app runs it — running Avalonia's dispatcher until the side is let go.
/// </summary>
internal sealed class AvaloniaSide : Side
{
    private readonly Thread _thread;
    private readonly CancellationTokenSource _stop = new();

    public AvaloniaSide()
    {
        using var started = new ManualResetEventSlim();
        Exception? failed = null;

        _thread = new Thread(() =>
        {
            try
            {
                AppBuilder.Configure<ParityApp>().UseWin32().UseSkia().UseHarfBuzz().SetupWithoutStarting();
            }
            catch (Exception ex)
            {
                failed = ex;
                started.Set();
                return;
            }

            started.Set();
            Dispatcher.UIThread.MainLoop(_stop.Token);
        })
        { IsBackground = true, Name = "Avalonia side" };

        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        started.Wait();

        if (failed is not null) throw new InvalidOperationException("Avalonia did not start", failed);
    }

    public override string Name => "Avalonia";

    public override Task<T> RunAsync<T>(Func<T> work) => Dispatcher.UIThread.InvokeAsync(work).GetTask();

    protected override ILayoutMedium Medium => AvaloniaMedium.OnThisThread;

    protected override LayoutStyle Style(bool paper) => paper ? AvaloniaStyles.Light : AvaloniaStyles.Dark;

    protected override byte[] Painted(LayoutPiece piece, int width, int height, LayoutInk ink, LayoutColor ground)
    {
        var groundBrush = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Avalonia.Media.Color.FromArgb(ground.A, ground.R, ground.G, ground.B));

        using var picture = AvaloniaPainter.Painted(piece, new LayoutRect(0, 0, width, height), 1, ink.Brush(), groundBrush)
                            ?? throw new InvalidOperationException("nothing was painted");

        var pixels = new byte[width * height * 4];
        unsafe
        {
            fixed (byte* into = pixels) picture.CopyPixels(new PixelRect(0, 0, width, height), (nint)into, pixels.Length, width * 4);
        }

        return pixels;
    }

    public override Task<byte[]> PngAsync(byte[] pixels, int width, int height) => RunAsync(() =>
    {
        var picture = AvaloniaPicture.Bitmap(new LayoutPixels(pixels, width, height, LayoutPixelFormat.Pbgra32));
        return AvaloniaPainter.Png(picture);
    });

    public override void Dispose() => _stop.Cancel();
}

/// <summary>
/// The application the Avalonia side runs: the simple theme, so a surface's scroll bars and menus have their templates, and Avalonia.Common's
/// control themes as an app merges them, so the panels a surface opens — the print panel's card — have theirs.
/// </summary>
internal sealed class ParityApp : Application
{
    private static readonly Uri CommonThemes = new("avares://Nexaflow.Visuals.Avalonia.Common/Themes/Generic.axaml");

    public override void Initialize()
    {
        Styles.Add(new SimpleTheme());
        Resources.MergedDictionaries.Add((IResourceProvider)AvaloniaXamlLoader.Load(CommonThemes));
    }
}
