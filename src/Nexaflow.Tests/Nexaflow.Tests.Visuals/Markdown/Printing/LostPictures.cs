using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Markdown.Pdf.Drawing;

namespace Nexaflow.Tests.Visuals.Markdown.Printing;

/// <summary>
/// Whoever read the document, where the picture is let go of — by another page drawn meanwhile — before the page is drawn again: answered
/// null the first <paramref name="lost"/> times it is asked for, arriving after each where <paramref name="arrives"/>, and then a pixel of red.
/// Nothing is ever on its way, so waiting for it is done at once.
/// </summary>
internal sealed class LostPictures(int lost, bool arrives = true) : IPdfResources
{
    private int _asked;
    private long _arrived;

    public event EventHandler? Arrived { add { } remove { } }

    public long PicturesArrived => Interlocked.Read(ref _arrived);

    public Task SettledAsync(CancellationToken ct) => Task.CompletedTask;

    public PdfRaster? Picture(string picture, long begun)
    {
        if (Interlocked.Increment(ref _asked) > lost) return new PdfRaster(new LayoutPixels([0, 0, 255, 255], 1, 1), stencil: false, smooth: false);

        if (arrives) Interlocked.Increment(ref _arrived);
        return null;
    }

    public IPdfFont? Font(string font) => null;

    public PdfRaster? Inline(string dictionary, string data, string? colourSpace, long begun) => null;

    public LayoutColor Colour(string space, ReadOnlySpan<double> components) => LayoutColor.Of(0, 0, 0);

    public PdfSmooth? Shading(string shading) => null;

    public byte[]? Transfer(string function) => null;

    public void Reading(PdfObjects objects)
    {
    }
}
