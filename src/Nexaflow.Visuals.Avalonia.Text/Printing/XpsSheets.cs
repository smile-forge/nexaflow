using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Skia.Helpers;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Printing;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using SkiaSharp;

namespace Nexaflow.Visuals.Avalonia.Text.Printing;

/// <summary>
/// Printed sheets written as an XPS document, the format Windows' spooler prints: each sheet painted by <see cref="AvaloniaPainter"/> — the
/// painter the screen is painted by — onto a page of a Skia XPS document, as vectors: words as the glyphs of their fonts, outlines as paths,
/// so a printer prints them at its own resolution. A sheet is laid when its turn comes and let go of once painted, so a long document holds one
/// sheet at a time.
/// </summary>
internal static class XpsSheets
{
    /// <summary>A point, the unit an XPS page is sized in by Skia, in device-independent pixels.</summary>
    private const float PointsPerDip = 72f / 96f;

    /// <summary>
    /// <paramref name="sheets"/> written to <paramref name="into"/> as an XPS document of pages <paramref name="page"/> says, each sheet standing in
    /// the page's printable area. Painted on the thread Avalonia draws on, a sheet at a time, giving the thread back between them; anything that
    /// must be rastered — a blend, a soft mask — is rastered at <paramref name="dpi"/>.
    /// </summary>
    public static async Task WriteAsync(IPrintedSheets sheets, PrintedPage page, double dpi, Stream into, CancellationToken ct)
    {
        using var output = new SKManagedWStream(into);
        using var document = SKDocument.CreateXps(output, (float)dpi) ?? throw new NotSupportedException("Skia writes no XPS on this machine");

        for (var index = 0; index < sheets.Count; index++)
        {
            ct.ThrowIfCancellationRequested();

            var sheet = await sheets.SheetAsync(index, ct);
            var canvas = document.BeginPage((float)page.Sheet.Width * PointsPerDip, (float)page.Sheet.Height * PointsPerDip);
            try
            {
                var drawn = new SheetDrawn(sheet, sheets.Ink.Brush(), page);
                drawn.Measure(page.Sheet.ToAvalonia());
                drawn.Arrange(new Rect(page.Sheet.ToAvalonia()));

                await DrawingContextHelper.RenderAsync(canvas, drawn, new Rect(page.Sheet.ToAvalonia()), new Vector(96, 96));
            }
            finally
            {
                document.EndPage();
            }
        }

        document.Close();
    }

    /// <summary>
    /// One sheet as a visual: the laid sheet painted where the printable area stands on the page, in the page's points. The scale is the
    /// visual's own, pushed as it paints, because the context it is rendered through sets the canvas's whole transform at every draw.
    /// </summary>
    private sealed class SheetDrawn(LayoutPiece sheet, IBrush ink, PrintedPage page) : Control
    {
        protected override Size MeasureOverride(Size availableSize) => page.Sheet.ToAvalonia();

        public override void Render(DrawingContext context)
        {
            var placed = Matrix.CreateTranslation(page.Printable.X, page.Printable.Y) * Matrix.CreateScale(PointsPerDip, PointsPerDip);

            using (context.PushTransform(placed))
            using (context.PushClip(new Rect(page.Printable.Size.ToAvalonia())))
                AvaloniaPainter.Paint(context, sheet, ink);
        }
    }
}
