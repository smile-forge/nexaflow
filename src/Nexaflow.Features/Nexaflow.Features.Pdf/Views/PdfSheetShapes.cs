using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Nexaflow.Features.Pdf.ViewModels;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Features.Pdf.Views;

/// <summary>
/// What is drawn over a page's sheet in the Pages tab, made from what the page says of it in the sheet's own units
/// (<see cref="PdfPageThumbnail"/>): the lines a split would cut along, a frame — the margins' room, or the part of the page the preview
/// shows — and how the preview moves the page.
/// </summary>
public static class PdfSheetShapes
{
    /// <summary>Cut lines as one figure; nothing for none.</summary>
    public static readonly IValueConverter Lines = new FuncValueConverter<IReadOnlyList<PdfThumbnailCut>?, Geometry?>(cuts =>
    {
        if (cuts is not { Count: > 0 }) return null;

        var figure = new StreamGeometry();
        using (var context = figure.Open())
        {
            foreach (var line in cuts)
            {
                context.BeginFigure(new Point(line.X1, line.Y1), isFilled: false);
                context.LineTo(new Point(line.X2, line.Y2));
                context.EndFigure(isClosed: false);
            }
        }

        return figure;
    });

    /// <summary>A rectangle on the sheet as a figure; nothing for none.</summary>
    public static readonly IValueConverter Frame = new FuncValueConverter<LayoutRect?, Geometry?>(area =>
        area is { } rect ? new RectangleGeometry(new Rect(rect.X, rect.Y, rect.Width, rect.Height)) : null);

    /// <summary>How the page is moved on its sheet; nothing, where it is not.</summary>
    public static readonly IValueConverter Placement = new FuncValueConverter<LayoutMatrix?, ITransform?>(placed =>
        placed is { } m ? new MatrixTransform(new Matrix(m.M11, m.M12, m.M21, m.M22, m.OffsetX, m.OffsetY)) : null);
}
