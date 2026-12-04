using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.Pdf.Rendering;
using Nexaflow.Localization;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Features.Pdf.ViewModels;

/// <summary>
/// One page in the Pages tab: its picture once drawn, the sheet it is drawn on, its number, and whether it is selected or the page being
/// read. It is the page its object is (<see cref="Id"/>) however it moves, so its picture and selection move with it; what it is drawn
/// from (<see cref="Look"/>) says when its picture must be drawn again.
/// </summary>
public sealed partial class PdfPageThumbnail : ObservableObject
{
    /// <summary>The widest a sheet is drawn, in device-independent pixels.</summary>
    public const double SheetBox = 120;

    /// <summary>The tallest a sheet is drawn.</summary>
    public const double SheetTallest = 160;

    internal PdfPageThumbnail(long? id, int look)
    {
        Id = id;
        Look = look;
    }

    /// <summary>The object that is the page in the document's text; null for a page that is no object of its own.</summary>
    internal long? Id { get; }

    /// <summary>What the page is drawn from, as <see cref="Markdown.Pdf.PdfDrawnPages.Look"/> stamps it.</summary>
    internal int Look { get; set; }

    /// <summary>The page's place in the document, from 1.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Name))]
    private int _number;

    /// <summary>The page drawn, once it is.</summary>
    [ObservableProperty] private BitmapSource? _picture;

    [ObservableProperty] private double _sheetWidth = SheetBox;

    [ObservableProperty] private double _sheetHeight = SheetTallest;

    [ObservableProperty] private bool _isSelected;

    /// <summary>Whether this is the page being read.</summary>
    [ObservableProperty] private bool _isCurrent;

    /// <summary>
    /// The lines the page would be cut along while a split is set up, drawn across the sheet — each marked where it crosses the page's
    /// artwork. None otherwise.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Name), nameof(ClearCutLines), nameof(CrossingCutLines))]
    private IReadOnlyList<PdfThumbnailCut> _cuts = [];

    /// <summary>
    /// What a screen reader says of the page: its number, and — while a split is set up — whether a cut would cross its artwork, which
    /// the sheet otherwise shows only in colour.
    /// </summary>
    public string Name => Cuts.Any(cut => cut.CrossesInk)
        ? Str.Format("Pdf.Pages.PageCrossedFormat", Number)
        : Str.Format("Pdf.Pages.PageFormat", Number);

    /// <summary>The cut lines that cross nothing, as one figure; null when there are none.</summary>
    public Geometry? ClearCutLines => CutLines(crossing: false);

    /// <summary>The cut lines that cross the page's artwork, as one figure; null when there are none.</summary>
    public Geometry? CrossingCutLines => CutLines(crossing: true);

    /// <summary>The room the margins would leave on the sheet while margins are set up, drawn as a frame; null otherwise.</summary>
    [ObservableProperty] private Geometry? _marginRoom;

    /// <summary>
    /// The page as the margins set up would leave it: its picture moved, and made smaller where it must be, into the room — what the
    /// sheet draws while margins are set up; no change otherwise, and while its content is not yet found.
    /// </summary>
    [ObservableProperty] private Transform _preview = Transform.Identity;

    /// <summary>What of the page the preview shows: its content alone, as margins move it; null shows it all.</summary>
    [ObservableProperty] private Geometry? _previewClip;

    /// <summary>Sizes the sheet to the proportions of a page <paramref name="page"/> large, as large as fits <see cref="SheetBox"/> by <see cref="SheetTallest"/>.</summary>
    internal void Fit(LayoutSize page)
    {
        if (page.Width <= 0 || page.Height <= 0) return;
        var scale = Math.Min(SheetBox / page.Width, SheetTallest / page.Height);
        SheetWidth = page.Width * scale;
        SheetHeight = page.Height * scale;
    }

    /// <summary>Draws <paramref name="cuts"/> across the sheet, those <paramref name="crossing"/> the artwork marked.</summary>
    internal void ShowCuts(IReadOnlyList<PdfPageCut> cuts, Func<PdfPageCut, bool> crossing) =>
        Cuts = cuts.Select(cut => cut.Vertical
                ? new PdfThumbnailCut(cut.At * SheetWidth, 0, cut.At * SheetWidth, SheetHeight, crossing(cut))
                : new PdfThumbnailCut(0, cut.At * SheetHeight, SheetWidth, cut.At * SheetHeight, crossing(cut)))
            .ToList();

    /// <summary>
    /// Draws on the sheet of a page <paramref name="page"/> large, in points, the <paramref name="room"/> its margins leave, and the page
    /// as <paramref name="placed"/> would leave it — its <paramref name="content"/> alone, moved; null for either draws none of it.
    /// </summary>
    internal void ShowMargins(LayoutSize page, LayoutRect? room, LayoutMatrix? placed, LayoutRect? content = null)
    {
        var scale = page.Width > 0 ? SheetWidth / page.Width : 0;
        MarginRoom = Frame(room, scale);
        PreviewClip = placed is null ? null : Frame(content, scale);
        Preview = placed is { } place && scale > 0
            ? Frozen(new MatrixTransform(new Matrix(place.M11, place.M12, place.M21, place.M22, place.OffsetX * scale, place.OffsetY * scale)))
            : Transform.Identity;
    }

    private static Transform Frozen(Transform transform)
    {
        transform.Freeze();
        return transform;
    }

    private static Geometry? Frame(LayoutRect? area, double scale)
    {
        if (area is not { } rect || scale <= 0) return null;

        var frame = new RectangleGeometry(new System.Windows.Rect(rect.X * scale, rect.Y * scale, rect.Width * scale, rect.Height * scale));
        frame.Freeze();
        return frame;
    }

    private Geometry? CutLines(bool crossing)
    {
        var lines = Cuts.Where(cut => cut.CrossesInk == crossing).ToList();
        if (lines.Count == 0) return null;

        var figure = new StreamGeometry();
        using (var context = figure.Open())
        {
            foreach (var line in lines)
            {
                context.BeginFigure(new System.Windows.Point(line.X1, line.Y1), isFilled: false, isClosed: false);
                context.LineTo(new System.Windows.Point(line.X2, line.Y2), isStroked: true, isSmoothJoin: false);
            }
        }

        figure.Freeze();
        return figure;
    }
}
