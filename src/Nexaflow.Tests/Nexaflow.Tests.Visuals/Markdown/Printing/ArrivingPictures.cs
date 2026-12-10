using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Printing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Printing;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Markdown.Pdf.Drawing;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown.Printing;

/// <summary>Whoever read the document: a picture is on its way until it is let through, and is then a pixel of red.</summary>
internal sealed class ArrivingPictures : IPdfResources
{
    private readonly TaskCompletionSource _settled = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile PdfRaster? _picture;

    public event EventHandler? Arrived;

    public long PicturesArrived => _picture is null ? 0 : 1;

    public Task SettledAsync(CancellationToken ct) => _settled.Task.WaitAsync(ct);

    /// <summary>The picture decoded: asked for again, it is there.</summary>
    public void LetThrough()
    {
        _picture = new PdfRaster(new LayoutPixels([0, 0, 255, 255], 1, 1), stencil: false, smooth: false);
        Arrived?.Invoke(this, EventArgs.Empty);
        _settled.TrySetResult();
    }

    public IPdfFont? Font(string font) => null;

    public PdfRaster? Picture(string picture, long begun) => _picture;

    public PdfRaster? Inline(string dictionary, string data, string? colourSpace, long begun) => null;

    public LayoutColor Colour(string space, ReadOnlySpan<double> components) => LayoutColor.Of(0, 0, 0);

    public PdfSmooth? Shading(string shading) => null;

    public byte[]? Transfer(string function) => null;

    public void Reading(PdfObjects objects)
    {
    }
}
