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
    /// the page's printable area, painted straight onto the page's canvas a sheet at a time; anything that must be rastered — a blend, a soft mask —
    /// is rastered at <paramref name="dpi"/>. Its letters are glyphs on the page, so how a screen smooths them is no matter (<see cref="PaintedLetters.Outlined"/>).
    /// </summary>
    public static async Task WriteAsync(IPrintedSheets sheets, PrintedPage page, double dpi, Stream into, CancellationToken ct)
    {
        using var output = new SKManagedWStream(into);
        using var document = SKDocument.CreateXps(output, (float)dpi) ?? throw new NotSupportedException("Skia writes no XPS on this machine");
        var ink = AvaloniaInk.Of(sheets.Ink.Brush());

        for (var index = 0; index < sheets.Count; index++)
        {
            ct.ThrowIfCancellationRequested();

            var sheet = await sheets.SheetAsync(index, ct);
            var canvas = document.BeginPage((float)page.Sheet.Width * PointsPerDip, (float)page.Sheet.Height * PointsPerDip);
            try
            {
                // The laid sheet where the printable area stands on the page, in the page's points.
                var placed = Matrix.CreateTranslation(page.Printable.X, page.Printable.Y) * Matrix.CreateScale(PointsPerDip, PointsPerDip);
                canvas.SetMatrix(placed.ToSkia());
                canvas.ClipRect(new SKRect(0, 0, (float)page.Printable.Width, (float)page.Printable.Height));
                AvaloniaPainter.Paint(canvas, sheet, ink, PaintedLetters.Outlined, placed);
            }
            finally
            {
                document.EndPage();
            }
        }

        document.Close();
    }
}
