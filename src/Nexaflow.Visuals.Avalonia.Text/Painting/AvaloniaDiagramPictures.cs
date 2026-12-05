using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Mermaid;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>
/// A Mermaid diagram as Nexaflow draws it on Avalonia (<see cref="IDiagramPictures"/>): read and laid out with the text Avalonia measures, painted
/// as the text surface paints it — the pictures laid out and painted on a thread of their own, away from every window, so a long conversion
/// neither waits on the screen nor holds it up. Avalonia's drawing needs no dispatcher on that thread, so it is a plain thread that ends with
/// the work.
/// </summary>
public sealed class AvaloniaDiagramPictures : IDiagramPictures
{
    /// <summary>How wide a diagram is laid out, in device-independent pixels.</summary>
    private const double Room = 900;

    /// <summary>How tall each of the two pictures is drawn side by side, so neither looks the lesser.</summary>
    private const double Height = 640;

    /// <summary>The widest either is drawn, a very wide one drawn shorter instead.</summary>
    private const double Widest = 1000;

    /// <summary>The space round and between the two pictures, and the band their letters stand in.</summary>
    private const double Gap = 24, Band = 48;

    public bool Draws(string mermaid) =>
        OffScreen.Troubles(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light, MermaidFenceParser.Language, mermaid).Count == 0;

    public Task<IReadOnlyList<string>> WordsAsync(string mermaid) => OnThreadOfItsOwn(() => Words(Laid(mermaid)));

    public Task<byte[]> SideBySideAsync(byte[] figure, string mermaid) => OnThreadOfItsOwn(() => SideBySide(figure, Laid(mermaid)));

    private static Laid Laid(string mermaid) => OffScreen.Lay(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light, MermaidFenceParser.Language, mermaid, Room);

    private static IReadOnlyList<string> Words(Laid laid) =>
        [.. laid.Root.SelfAndDescendants().Where(piece => piece.Kind == MermaidPiece.Words && piece.Words is not null).Select(piece => piece.Words!.Glyphs.Text)];

    private static byte[] SideBySide(byte[] figure, Laid laid)
    {
        using var stream = new MemoryStream(figure);
        using var original = new Bitmap(stream);

        var (left, right) = (Fitted(original.PixelSize.Width, original.PixelSize.Height), Fitted(laid.Size.Width, laid.Size.Height));
        var size = new Size(Gap + left.Width + Gap + right.Width + Gap, Band + Math.Max(left.Height, right.Height) + Gap);
        var ink = AvaloniaStyles.Light.Text.Brush();

        using var picture = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(size.Width), (int)Math.Ceiling(size.Height)), new Vector(96, 96));
        using (var dc = picture.CreateDrawingContext())
        {
            dc.FillRectangle(Brushes.White, new Rect(size));
            Letter(dc, "A", Gap, ink);
            Letter(dc, "B", Gap + left.Width + Gap, ink);
            dc.DrawImage(original, new Rect(Gap, Band, left.Width, left.Height));

            var placed = Matrix.CreateScale(right.Width / Math.Max(1, laid.Size.Width), right.Height / Math.Max(1, laid.Size.Height))
                         * Matrix.CreateTranslation(Gap + left.Width + Gap, Band);
            using (dc.PushTransform(placed)) AvaloniaPainter.Paint(dc, laid.Root, ink, device: placed);
        }

        return AvaloniaPainter.Png(picture);
    }

    /// <summary>A picture <paramref name="width"/> by <paramref name="height"/> drawn <see cref="Height"/> tall, or <see cref="Widest"/> wide where that is less.</summary>
    private static Size Fitted(double width, double height)
    {
        var scale = Math.Min(Height / Math.Max(1, height), Widest / Math.Max(1, width));
        return new Size(Math.Max(1, width * scale), Math.Max(1, height * scale));
    }

    private static void Letter(DrawingContext dc, string letter, double x, IBrush ink) =>
        dc.DrawText(new FormattedText(letter, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(AvaloniaStyles.TextFont), 28, ink), new Point(x, 6));

    /// <summary><paramref name="work"/> done on a thread of its own, which ends with it.</summary>
    private static Task<T> OnThreadOfItsOwn<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                done.SetResult(work());
            }
            catch (Exception ex)
            {
                done.SetException(ex);
            }
        })
        { IsBackground = true, Name = "Diagram picture" };

        thread.Start();
        return done.Task;
    }
}
