using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.Pdf.Rendering;
using Nexaflow.Localization;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Features.Pdf.ViewModels;

/// <summary>
/// One page in the Pages tab: its picture once drawn, the sheet it is drawn on, its number, and whether it is selected or the page being
/// read. It is the page its object is (<see cref="Id"/>) however it moves, so its picture and selection move with it; what it is drawn
/// from (<see cref="Look"/>) says when its picture must be drawn again. What is drawn over the sheet — cut lines, the margins' room, the
/// page moved into it — is said here in the sheet's own units, and drawn by the view.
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

    /// <summary>What the page is drawn from, as <see cref="Markdown.Pdf.PdfPageFacts.Look"/> stamps it.</summary>
    internal int Look { get; set; }

    /// <summary>The page's place in the document, from 1.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Name))]
    private int _number;

    /// <summary>The page drawn, once it is.</summary>
    [ObservableProperty] private Bitmap? _picture;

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
    [NotifyPropertyChangedFor(nameof(Name), nameof(ClearCuts), nameof(CrossingCuts))]
    private IReadOnlyList<PdfThumbnailCut> _cuts = [];

    /// <summary>
    /// What a screen reader says of the page: its number, and — while a split is set up — whether a cut would cross its artwork, which
    /// the sheet otherwise shows only in colour.
    /// </summary>
    public string Name => Cuts.Any(cut => cut.CrossesInk)
        ? Str.Format("Pdf.Pages.PageCrossedFormat", Number)
        : Str.Format("Pdf.Pages.PageFormat", Number);

    /// <summary>The cut lines that cross nothing.</summary>
    public IReadOnlyList<PdfThumbnailCut> ClearCuts => Cuts.Where(cut => !cut.CrossesInk).ToList();

    /// <summary>The cut lines that cross the page's artwork.</summary>
    public IReadOnlyList<PdfThumbnailCut> CrossingCuts => Cuts.Where(cut => cut.CrossesInk).ToList();

    /// <summary>The room the margins would leave on the sheet while margins are set up, on the sheet; null otherwise.</summary>
    [ObservableProperty] private LayoutRect? _marginRoom;

    /// <summary>
    /// The page as the margins set up would leave it: how its picture is moved, and made smaller where it must be, into the room — what
    /// the sheet draws while margins are set up; null, no change, otherwise and while its content is not yet found.
    /// </summary>
    [ObservableProperty] private LayoutMatrix? _preview;

    /// <summary>What of the page the preview shows, on the sheet: its content alone, as margins move it; null shows it all.</summary>
    [ObservableProperty] private LayoutRect? _previewClip;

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
        MarginRoom = OnSheet(room, scale);
        PreviewClip = placed is null ? null : OnSheet(content, scale);
        Preview = placed is { } place && scale > 0
            ? place with { OffsetX = place.OffsetX * scale, OffsetY = place.OffsetY * scale }
            : null;
    }

    /// <summary><paramref name="area"/>, in points on the page, as it falls on the sheet; null where there is none.</summary>
    private static LayoutRect? OnSheet(LayoutRect? area, double scale) =>
        area is { } rect && scale > 0 ? new LayoutRect(rect.X * scale, rect.Y * scale, rect.Width * scale, rect.Height * scale) : null;
}
