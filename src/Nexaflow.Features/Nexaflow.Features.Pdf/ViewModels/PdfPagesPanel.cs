using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;

using Nexaflow.Features.Pdf.Editing;
using Nexaflow.Features.Pdf.Rendering;
using Nexaflow.Visuals.Common.Behaviors;
using Nexaflow.Localization;
using Nexaflow.Visuals.Common.Previews;
using Nexaflow.Media;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Markdown.Pdf.Editing;

namespace Nexaflow.Features.Pdf.ViewModels;

/// <summary>
/// The Pages tab: a thumbnail of every page in the order the document now has, the page being read marked, and the
/// page edits — pages dragged or moved into a new place, deleted, split into the pages printed on them or merged several
/// to a sheet, set on paper of another size, a picture or another PDF inserted between two — each an edit of the
/// document's text, kept only when it is saved.
/// </summary>
public sealed partial class PdfPagesPanel : ObservableObject, IDisposable
{
    private readonly PdfDocumentSession _session;
    private readonly IShellServices _shell;
    private readonly Func<int, bool> _goToPage;
    private readonly PdfThumbnails _thumbnails;
    private readonly CancellationTokenSource _lifetime = new();

    /// <summary>The parts a page may be split into, and the pages a sheet may be merged from.</summary>
    private static readonly int[] SheetParts = [2, 3, 4];

    /// <summary>Every line a split may cut a page along — what a page's picture is read for, once, whatever is chosen.</summary>
    private static readonly IReadOnlyList<PdfPageCut> EveryCut =
        SheetParts.SelectMany(count => Cuts(PdfSplitLayout.Strip(count, across: true)).Concat(Cuts(PdfSplitLayout.Strip(count, across: false))))
            .Distinct().ToList();

    /// <summary>The longer side of the picture a page's cuts are read from, in pixels.</summary>
    private const int InkLongest = 480;

    private const double MillimetresPerPoint = 25.4 / 72;
    private const double InchesPerPoint = 1.0 / 72;

    /// <summary>
    /// Which of <see cref="EveryCut"/> each page's artwork crosses, by what the page is drawn from (<see cref="PdfPageFacts.Look"/>) —
    /// read while a split is set up.
    /// </summary>
    private readonly Dictionary<int, IReadOnlyDictionary<PdfPageCut, bool>> _ink = new();

    private CancellationTokenSource? _inspecting;

    /// <summary>
    /// The box each page's content covers, in points as the page is shown, by what the page is drawn from — null for a page
    /// with nothing on it — found while margins are set up.
    /// </summary>
    private readonly Dictionary<int, LayoutRect?> _content = new();

    private CancellationTokenSource? _measuring;

    internal PdfPagesPanel(PdfDocumentSession session, IShellServices shell, Func<int, bool> goToPage)
    {
        _session = session;
        _shell = shell;
        _goToPage = goToPage;
        _thumbnails = new PdfThumbnails(_session);

        SheetEdits =
        [
            new(PdfSheetEdit.Split, Str.Get("Pdf.Sheet.Split")),
            new(PdfSheetEdit.Merge, Str.Get("Pdf.Sheet.Merge")),
            new(PdfSheetEdit.Size, Str.Get("Pdf.Sheet.Size")),
            new(PdfSheetEdit.Margins, Str.Get("Pdf.Sheet.Margins")),
        ];
        SplitCounts = SheetParts.Select(count => new PdfSplitChoice<int>(count, Str.Format("Pdf.Split.PartsFormat", count))).ToList();
        _allSplitDirections =
        [
            new(PdfSplitDirection.Auto, Str.Get("Pdf.Split.Direction.Auto")),
            new(PdfSplitDirection.Across, Str.Get("Pdf.Split.Direction.Across")),
            new(PdfSplitDirection.Down, Str.Get("Pdf.Split.Direction.Down")),
            new(PdfSplitDirection.Grid, Str.Get("Pdf.Split.Direction.Grid")),
        ];
        _allSplitOrders =
        [
            new(PdfSplitOrder.AsTheyLie, Str.Get("Pdf.Split.Order.AsTheyLie")),
            new(PdfSplitOrder.FoldedBooklet, Str.Get("Pdf.Split.Order.FoldedBooklet")),
            new(PdfSplitOrder.DoubleSidedCut, Str.Get("Pdf.Split.Order.DoubleSidedCut")),
        ];
        MergeCounts = SheetParts.Select(count => new PdfSplitChoice<int>(count, Str.Format("Pdf.Merge.PartsFormat", count))).ToList();
        MergeDirections =
        [
            new(PdfSplitDirection.Auto, Str.Get("Pdf.Merge.Direction.Auto")),
            new(PdfSplitDirection.Across, Str.Get("Pdf.Split.Direction.Across")),
            new(PdfSplitDirection.Down, Str.Get("Pdf.Split.Direction.Down")),
        ];
        MergePapers =
        [
            new(PdfMergePaper.None, Str.Get("Pdf.Merge.Paper.None")),
            new(PdfMergePaper.ThePagesOwn, Str.Get("Pdf.Merge.Paper.ThePagesOwn")),
            .. PdfPaper.Named.Select(paper => new PdfSplitChoice<PdfMergePaper>(PdfMergePaper.Of(paper.Size),
                Str.Format("Pdf.Merge.Paper.OnFormat", Str.Get($"Pdf.Paper.{paper.Key}")))),
        ];
        SizePapers =
        [
            .. PdfPaper.Named.Select(paper => new PdfSplitChoice<PdfPaper?>(paper, Str.Get($"Pdf.Paper.{paper.Key}"))),
            new(null, Str.Get("Pdf.Size.Custom")),
        ];
        SizeUnits =
        [
            new(MillimetresPerPoint, Str.Get("Pdf.Size.Millimetres")),
            new(InchesPerPoint, Str.Get("Pdf.Size.Inches")),
        ];
        SizeOrientations =
        [
            new(PdfOrientation.Auto, Str.Get("Pdf.Size.Orientation.Auto")),
            new(PdfOrientation.Portrait, Str.Get("Pdf.Size.Orientation.Portrait")),
            new(PdfOrientation.Landscape, Str.Get("Pdf.Size.Orientation.Landscape")),
        ];
        SizeFits =
        [
            new(PdfContentFit.Scale, Str.Get("Pdf.Size.Fit.Scale")),
            new(PdfContentFit.Keep, Str.Get("Pdf.Size.Fit.Keep")),
        ];
        MarginAcrossChoices =
        [
            new(PdfMarginAcross.Centre, Str.Get("Pdf.Margins.Across.Centre")),
            new(PdfMarginAcross.Left, Str.Get("Pdf.Margins.Across.Left")),
        ];
        MarginDownChoices =
        [
            new(PdfMarginDown.Top, Str.Get("Pdf.Margins.Down.Top")),
            new(PdfMarginDown.Centre, Str.Get("Pdf.Margins.Down.Centre")),
        ];

        _sheetEdit = SheetEdits[0];
        _splitCount = SplitCounts[0];
        _splitDirection = _allSplitDirections[0];
        _splitOrder = _allSplitOrders[0];
        _mergeCount = MergeCounts[0];
        _mergeDirection = MergeDirections[0];
        _mergePaper = MergePapers[0];
        MergeBookletCuts =
        [
            new(PdfBookletCut.Uncut, Str.Get("Pdf.Merge.Cut.Uncut")),
            new(PdfBookletCut.Stacked, Str.Get("Pdf.Merge.Cut.Stacked")),
            new(PdfBookletCut.Copies, Str.Get("Pdf.Merge.Cut.Copies")),
        ];
        _mergeBookletCut = MergeBookletCuts[0];
        _sizePaper = SizePapers[1];
        _sizeUnit = SizeUnits[0];
        _sizeOrientation = SizeOrientations[0];
        _sizeFit = SizeFits[0];
        _customWidth = Measure(PdfPaper.A4.Size.Width);
        _customHeight = Measure(PdfPaper.A4.Size.Height);
        _marginUnit = SizeUnits[0];
        _marginAcross = MarginAcrossChoices[0];
        _marginDown = MarginDownChoices[0];
        var margin = InUnit(PdfMargins.DefaultMillimetres * PdfMargins.PointsPerMillimetre, MillimetresPerPoint);
        _marginTop = margin;
        _marginBottom = margin;
        _marginLeft = margin;
        _marginRight = margin;
    }

    /// <summary>Every page, in order.</summary>
    public ObservableCollection<PdfPageThumbnail> Pages { get; } = [];

    /// <summary>
    /// Whether the pages can be edited — not in a document whose XFA form lays the whole document out itself.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NotEditableMessage))]
    [NotifyCanExecuteChangedFor(nameof(ReorderCommand), nameof(DeleteSelectedCommand), nameof(InsertImagesAtCommand),
        nameof(InsertPdfsAtCommand), nameof(MoveSelectionCommand), nameof(BeginSplitCommand), nameof(BeginMergeCommand),
        nameof(BeginResizeCommand), nameof(BeginMarginsCommand), nameof(BeginSheetEditCommand), nameof(ApplySheetEditCommand))]
    private bool _canEdit;

    /// <summary>Why the pages cannot be edited, where they cannot.</summary>
    public string NotEditableMessage => CanEdit ? string.Empty : Str.Get("Pdf.Pages.NotEditableXfa");

    /// <summary>The pages selected, in order.</summary>
    public int SelectedCount => Pages.Count(page => page.IsSelected);

    // ── Sheets: split, merged, set on paper ───────────────────────────────

    /// <summary>
    /// Whether a split, a merge, a new page size or margins are being set up, in the bar above the pages — a split's cut
    /// lines drawn on the pages it would cut, margins' room and the content placed in it on the pages they are for.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSplitShown), nameof(IsMergeShown), nameof(IsSizeShown), nameof(IsMarginsShown), nameof(MergeSummary))]
    [NotifyCanExecuteChangedFor(nameof(BeginSplitCommand), nameof(BeginMergeCommand), nameof(BeginResizeCommand),
        nameof(BeginMarginsCommand), nameof(BeginSheetEditCommand), nameof(ApplySheetEditCommand))]
    private bool _isEditingSheets;

    /// <summary>
    /// Whether what is set up is for every page — the bar opened from the toolbar, the edit chosen in it — rather than for
    /// the pages selected.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SheetHeading), nameof(MergeSummary))]
    [NotifyCanExecuteChangedFor(nameof(ApplySheetEditCommand))]
    private bool _appliesToAll;

    /// <summary>The edits the bar sets up.</summary>
    public IReadOnlyList<PdfSplitChoice<PdfSheetEdit>> SheetEdits { get; }

    /// <summary>Which edit the bar sets up.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSplitShown), nameof(IsMergeShown), nameof(IsSizeShown), nameof(IsMarginsShown), nameof(SheetHeading), nameof(ApplyLabel), nameof(MergeSummary))]
    [NotifyCanExecuteChangedFor(nameof(ApplySheetEditCommand))]
    private PdfSplitChoice<PdfSheetEdit> _sheetEdit;

    public bool IsSplitShown => IsEditingSheets && SheetEdit.Value == PdfSheetEdit.Split;

    public bool IsMergeShown => IsEditingSheets && SheetEdit.Value == PdfSheetEdit.Merge;

    public bool IsSizeShown => IsEditingSheets && SheetEdit.Value == PdfSheetEdit.Size;

    public bool IsMarginsShown => IsEditingSheets && SheetEdit.Value == PdfSheetEdit.Margins;

    /// <summary>What the bar is headed: the edit, and the pages it is for.</summary>
    public string SheetHeading => Str.Get($"Pdf.Sheet.Heading.{SheetEdit.Value}{(AppliesToAll ? "All" : "Selected")}");

    /// <summary>What the bar's button that does the edit says.</summary>
    public string ApplyLabel => Str.Get($"Pdf.Sheet.Apply.{SheetEdit.Value}");

    /// <summary>How many parts a page may be split into.</summary>
    public IReadOnlyList<PdfSplitChoice<int>> SplitCounts { get; }

    /// <summary>Which ways a page may be cut into the parts chosen: in a row, or — for four — in a grid, two by two.</summary>
    public IReadOnlyList<PdfSplitChoice<PdfSplitDirection>> SplitDirections =>
        PdfSplitLayout.Square(SplitCount.Value) is null
            ? _allSplitDirections.Where(choice => choice.Value != PdfSplitDirection.Grid).ToList()
            : _allSplitDirections;

    private readonly IReadOnlyList<PdfSplitChoice<PdfSplitDirection>> _allSplitDirections;

    /// <summary>
    /// The orders the pages split off may be put in: as they lie; a folded booklet's halves unfolded — for halves only; or
    /// sheets printed on both sides and cut, each leaf's front then its back.
    /// </summary>
    public IReadOnlyList<PdfSplitChoice<PdfSplitOrder>> SplitOrders =>
        SplitCount.Value == 2 && SplitDirection.Value != PdfSplitDirection.Grid
            ? _allSplitOrders
            : _allSplitOrders.Where(choice => choice.Value != PdfSplitOrder.FoldedBooklet).ToList();

    private readonly IReadOnlyList<PdfSplitChoice<PdfSplitOrder>> _allSplitOrders;

    /// <summary>How many parts each page is split into.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SplitDirections), nameof(SplitOrders))]
    private PdfSplitChoice<int> _splitCount;

    /// <summary>Which way each page is cut.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SplitOrders))]
    private PdfSplitChoice<PdfSplitDirection> _splitDirection;

    /// <summary>What order the pages split off are put in.</summary>
    [ObservableProperty] private PdfSplitChoice<PdfSplitOrder> _splitOrder;

    /// <summary>Which pages' artwork a cut would cross, said where there are any.</summary>
    [ObservableProperty] private string _splitWarning = string.Empty;

    /// <summary>Whether some of the pages to be split are still being checked for artwork across their cuts.</summary>
    [ObservableProperty] private bool _isCheckingCuts;

    /// <summary>The checking of the cuts last set going: complete once every page with cuts drawn has been checked.</summary>
    internal Task CutsInspected { get; private set; } = Task.CompletedTask;

    /// <summary>How many pages may be merged to a sheet.</summary>
    public IReadOnlyList<PdfSplitChoice<int>> MergeCounts { get; }

    /// <summary>Which ways pages may be put together on a sheet.</summary>
    public IReadOnlyList<PdfSplitChoice<PdfSplitDirection>> MergeDirections { get; }

    /// <summary>What a sheet of pages merged may be made as large as.</summary>
    public IReadOnlyList<PdfSplitChoice<PdfMergePaper>> MergePapers { get; }

    /// <summary>How many pages are merged to each sheet.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanFoldBooklet), nameof(MergeSummary))]
    [NotifyCanExecuteChangedFor(nameof(ApplySheetEditCommand))]
    private PdfSplitChoice<int> _mergeCount;

    /// <summary>Which way the pages are put together on each sheet.</summary>
    [ObservableProperty] private PdfSplitChoice<PdfSplitDirection> _mergeDirection;

    /// <summary>What each sheet is made as large as.</summary>
    [ObservableProperty] private PdfSplitChoice<PdfMergePaper> _mergePaper;

    /// <summary>
    /// Whether the pages, in reading order, are folded into a booklet's sheets for printing — for two to a sheet only.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MergeSummary))]
    private bool _mergeBooklet;

    /// <summary>Whether a booklet can be folded from the pages to a sheet chosen: only from two.</summary>
    public bool CanFoldBooklet => MergeCount.Value == 2;

    /// <summary>
    /// How a booklet's sheets may be printed: each on a paper of its own, or two to a paper and the pile cut across — into one
    /// booklet, or two copies.
    /// </summary>
    public IReadOnlyList<PdfSplitChoice<PdfBookletCut>> MergeBookletCuts { get; }

    /// <summary>How the booklet's sheets are printed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MergeSummary))]
    private PdfSplitChoice<PdfBookletCut> _mergeBookletCut;

    /// <summary>How many pages go onto how many sheets.</summary>
    public string MergeSummary
    {
        get
        {
            if (!IsMergeShown) return string.Empty;
            var pages = Targets().Count;
            if (!(MergeBooklet && CanFoldBooklet))
                return Str.Format("Pdf.Merge.SummaryFormat", pages, (pages + MergeCount.Value - 1) / MergeCount.Value);

            // A booklet sheet is a paper's two sides; cut, two of them share a paper.
            var bookletSheets = (pages + 3) / 4;
            return MergeBookletCut.Value switch
            {
                PdfBookletCut.Stacked => Str.Format("Pdf.Merge.SummaryStackedFormat", pages, (bookletSheets + 1) / 2),
                PdfBookletCut.Copies  => Str.Format("Pdf.Merge.SummaryCopiesFormat", pages, bookletSheets),
                _                     => Str.Format("Pdf.Merge.SummaryFormat", pages, bookletSheets * 2),
            };
        }
    }

    /// <summary>The papers a page may be set on, and one of its own size.</summary>
    public IReadOnlyList<PdfSplitChoice<PdfPaper?>> SizePapers { get; }

    /// <summary>What a size of its own is given in: points to the unit, each.</summary>
    public IReadOnlyList<PdfSplitChoice<double>> SizeUnits { get; }

    /// <summary>Which ways up a page may be set.</summary>
    public IReadOnlyList<PdfSplitChoice<PdfOrientation>> SizeOrientations { get; }

    /// <summary>What may happen to a page's content on its new paper.</summary>
    public IReadOnlyList<PdfSplitChoice<PdfContentFit>> SizeFits { get; }

    /// <summary>The paper each page is set on: a named one, or one of its own size (null).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomSize))]
    [NotifyCanExecuteChangedFor(nameof(ApplySheetEditCommand))]
    private PdfSplitChoice<PdfPaper?> _sizePaper;

    /// <summary>Whether the paper is one of its own size, given below.</summary>
    public bool IsCustomSize => SizePaper.Value is null;

    /// <summary>The unit a size of its own is given in.</summary>
    [ObservableProperty] private PdfSplitChoice<double> _sizeUnit;

    /// <summary>A size of its own: how wide, in <see cref="SizeUnit"/>.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplySheetEditCommand))]
    private string _customWidth;

    /// <summary>A size of its own: how tall, in <see cref="SizeUnit"/>.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplySheetEditCommand))]
    private string _customHeight;

    /// <summary>Which way up each page is set.</summary>
    [ObservableProperty] private PdfSplitChoice<PdfOrientation> _sizeOrientation;

    /// <summary>What happens to each page's content on its new paper.</summary>
    [ObservableProperty] private PdfSplitChoice<PdfContentFit> _sizeFit;

    /// <summary>Where a page's content may sit across the room its margins leave.</summary>
    public IReadOnlyList<PdfSplitChoice<PdfMarginAcross>> MarginAcrossChoices { get; }

    /// <summary>Where a page's content may sit down the room its margins leave.</summary>
    public IReadOnlyList<PdfSplitChoice<PdfMarginDown>> MarginDownChoices { get; }

    /// <summary>The unit the margins are given in.</summary>
    [ObservableProperty] private PdfSplitChoice<double> _marginUnit;

    /// <summary>The top margin, in <see cref="MarginUnit"/>.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplySheetEditCommand))]
    private string _marginTop;

    /// <summary>The bottom margin, in <see cref="MarginUnit"/>.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplySheetEditCommand))]
    private string _marginBottom;

    /// <summary>The left margin, in <see cref="MarginUnit"/>.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplySheetEditCommand))]
    private string _marginLeft;

    /// <summary>The right margin, in <see cref="MarginUnit"/>.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplySheetEditCommand))]
    private string _marginRight;

    /// <summary>Where each page's content sits across its room.</summary>
    [ObservableProperty] private PdfSplitChoice<PdfMarginAcross> _marginAcross;

    /// <summary>Where each page's content sits down its room.</summary>
    [ObservableProperty] private PdfSplitChoice<PdfMarginDown> _marginDown;

    /// <summary>
    /// Whether every page's content is made as small as the one that must be made smallest, so the text is one size
    /// throughout, rather than each only as small as it must be.
    /// </summary>
    [ObservableProperty] private bool _marginsSameScale = true;

    /// <summary>Whether some of the pages margins are set on are still being looked at for where their content is.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplySheetEditCommand))]
    private bool _isFindingContent;

    /// <summary>Which pages margins leave as they are, and why, said where there are any.</summary>
    [ObservableProperty] private string _marginsNote = string.Empty;

    /// <summary>The finding of the pages' content last set going: complete once every page margins are set on has been looked at.</summary>
    internal Task ContentFound { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// Brings the thumbnails into line with <paramref name="pages"/>: those gone removed, the rest moved, the new added — each kept
    /// thumbnail the same object, so its picture and selection go where its page goes — and those drawn from something else now drawn
    /// again.
    /// </summary>
    internal void Show(PdfPageFacts pages)
    {
        var ids = Enumerable.Range(0, pages.Count).Select(pages.PageObject).ToList();
        var wanted = ids.OfType<long>().ToHashSet();
        for (var i = Pages.Count - 1; i >= 0; i--)
        {
            if (Pages[i].Id is { } id && wanted.Contains(id)) continue;
            _thumbnails.Forget(Pages[i]);
            Pages[i].PropertyChanged -= OnThumbnailChanged;
            Pages.RemoveAt(i);
        }

        var known = Pages.Where(page => page.Id is not null).ToDictionary(page => page.Id!.Value);
        for (var i = 0; i < ids.Count; i++)
        {
            var id = ids[i];
            var look = pages.Look(i);
            if (i < Pages.Count && Pages[i].Id is { } there && there == id)
            {
                Restate(Pages[i], look);
                continue;
            }

            if (id is { } page && known.TryGetValue(page, out var existing))
            {
                Pages.Move(Pages.IndexOf(existing), i);
                Restate(existing, look);
                continue;
            }

            var added = new PdfPageThumbnail(id, look);
            added.PropertyChanged += OnThumbnailChanged;
            Pages.Insert(i, added);
        }

        for (var i = 0; i < Pages.Count; i++)
        {
            Pages[i].Number = i + 1;
            Pages[i].Fit(pages.Size(i));
        }

        Selected();
    }

    /// <summary>A page now drawn from <paramref name="look"/>: drawn again, where that is not what it was drawn from.</summary>
    private void Restate(PdfPageThumbnail page, int look)
    {
        if (page.Look == look) return;
        page.Look = look;
        _thumbnails.Restated(page);
    }

    /// <summary>Marks page <paramref name="number"/> (from 1) as the one being read.</summary>
    internal void MarkCurrent(int number)
    {
        for (var i = 0; i < Pages.Count; i++)
            Pages[i].IsCurrent = i == number - 1;
    }

    /// <summary>A thumbnail's row came into view, its picture wanted <paramref name="width"/> pixels wide.</summary>
    public void Realized(PdfPageThumbnail page, int width) => _thumbnails.Realized(page, width);

    /// <summary>A thumbnail's row left view.</summary>
    public void Unrealized(PdfPageThumbnail page) => _thumbnails.Unrealized(page);

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task Reorder(ReorderRequest request)
    {
        var indices = request.Items.OfType<PdfPageThumbnail>().Select(page => Pages.IndexOf(page)).Where(index => index >= 0).ToList();
        return indices.Count > 0 ? EditAsync(() => _session.MoveAsync(indices, request.ToIndex)) : Task.CompletedTask;
    }

    [RelayCommand(CanExecute = nameof(CanDeleteSelected))]
    private Task DeleteSelected()
    {
        var indices = SelectedIndices();
        return indices.Count > 0 ? EditAsync(() => _session.DeleteAsync(indices)) : Task.CompletedTask;
    }

    private bool CanDeleteSelected() => CanEdit && SelectedCount > 0 && SelectedCount < Pages.Count;

    /// <summary>Pictures picked, each inserted into gap <paramref name="gap"/> as a page.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task InsertImagesAt(int gap) => InsertAsync(gap, pictures: true);

    /// <summary>PDFs picked, every page of each inserted into gap <paramref name="gap"/>.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task InsertPdfsAt(int gap) => InsertAsync(gap, pictures: false);

    /// <summary>The selected pages moved one place up (<paramref name="step"/> -1) or down (1), together.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task MoveSelection(int step)
    {
        var indices = SelectedIndices();
        if (indices.Count == 0) return Task.CompletedTask;

        var gap = step < 0 ? indices[0] - 1 : indices[^1] + 2;
        if (gap < 0 || gap > Pages.Count) return Task.CompletedTask;
        return EditAsync(() => _session.MoveAsync(indices, gap));
    }

    /// <summary>Sets up a split of the selected pages: their cut lines drawn, and checked against their artwork.</summary>
    [RelayCommand(CanExecute = nameof(CanBeginSplit))]
    private void BeginSplit() => OpenSheetEdit(PdfSheetEdit.Split, all: false);

    private bool CanBeginSplit() => CanEdit && !IsEditingSheets && SelectedCount > 0;

    /// <summary>Sets up a merge of the selected pages onto sheets.</summary>
    [RelayCommand(CanExecute = nameof(CanBeginMerge))]
    private void BeginMerge() => OpenSheetEdit(PdfSheetEdit.Merge, all: false);

    private bool CanBeginMerge() => CanEdit && !IsEditingSheets && SelectedCount >= 2;

    /// <summary>Sets up setting the selected pages on paper of another size.</summary>
    [RelayCommand(CanExecute = nameof(CanBeginSplit))]
    private void BeginResize() => OpenSheetEdit(PdfSheetEdit.Size, all: false);

    /// <summary>Sets up setting the selected pages' content within margins.</summary>
    [RelayCommand(CanExecute = nameof(CanBeginSplit))]
    private void BeginMargins() => OpenSheetEdit(PdfSheetEdit.Margins, all: false);

    /// <summary>Sets up a split, a merge or a new size for every page, the edit chosen in the bar.</summary>
    [RelayCommand(CanExecute = nameof(CanBeginSheetEdit))]
    private void BeginSheetEdit() => OpenSheetEdit(SheetEdit.Value, all: true);

    private bool CanBeginSheetEdit() => CanEdit && !IsEditingSheets && Pages.Count > 0;

    /// <summary>What is set up in the bar done, as one edit.</summary>
    [RelayCommand(CanExecute = nameof(CanApplySheetEdit))]
    private Task ApplySheetEdit()
    {
        var indices = Targets();
        switch (SheetEdit.Value)
        {
            case PdfSheetEdit.Split:
                var (parts, cut, order) = (SplitCount.Value, SplitDirection.Value, SplitOrder.Value);
                EndSheetEdit();
                return EditAsync(() => _session.SplitAsync(indices, parts, cut, order));
            case PdfSheetEdit.Merge:
                var fold = MergeBooklet && CanFoldBooklet;
                var (pages, put, paper, printed) = (MergeCount.Value, MergeDirection.Value, MergePaper.Value, fold ? MergeBookletCut.Value : PdfBookletCut.Uncut);
                EndSheetEdit();
                return EditAsync(() => _session.MergeAsync(indices, pages, put, fold, paper, printed));
            case PdfSheetEdit.Margins:
                if (Margins() is not { } margins) return Task.CompletedTask;
                var content = indices
                    .Where(index => _content.TryGetValue(Pages[index].Look, out var box) && box is not null)
                    .ToDictionary(index => index, index => _content[Pages[index].Look]!.Value);
                var sameScale = MarginsSameScale;
                EndSheetEdit();
                return EditAsync(() => _session.SetMarginsAsync(content, margins, sameScale));
            default:
                if (Sizing() is not { } sizing) return Task.CompletedTask;
                EndSheetEdit();
                return EditAsync(() => _session.ResizeAsync(indices, sizing));
        }
    }

    private bool CanApplySheetEdit() => CanEdit && IsEditingSheets && SheetEdit.Value switch
    {
        PdfSheetEdit.Merge   => Targets().Count >= 2,
        PdfSheetEdit.Size    => Targets().Count > 0 && Sizing() is not null,
        PdfSheetEdit.Margins => Margins() is not null && !IsFindingContent
                                && Targets().Any(index => _content.TryGetValue(Pages[index].Look, out var box) && box is not null),
        _                    => Targets().Count > 0,
    };

    [RelayCommand]
    private void CancelSheetEdit() => EndSheetEdit();

    partial void OnSheetEditChanged(PdfSplitChoice<PdfSheetEdit> value)
    {
        ShowCuts();
        ShowMargins();
    }

    partial void OnSplitCountChanged(PdfSplitChoice<int> value)
    {
        KeepSplitChoices();
        ShowCuts();
    }

    partial void OnSplitDirectionChanged(PdfSplitChoice<PdfSplitDirection> value)
    {
        KeepSplitChoices();
        ShowCuts();
    }

    /// <summary>A way of cutting, or an order, the parts now chosen do not allow gives way to the first that they do.</summary>
    private void KeepSplitChoices()
    {
        if (!SplitDirections.Contains(SplitDirection)) SplitDirection = SplitDirections[0];
        if (!SplitOrders.Contains(SplitOrder)) SplitOrder = SplitOrders[0];
    }

    partial void OnMergeCountChanged(PdfSplitChoice<int> value)
    {
        if (!CanFoldBooklet) MergeBooklet = false;
    }

    /// <summary>A size of its own keeps its size when its unit changes: the figures given are said again in the new unit.</summary>
    partial void OnSizeUnitChanged(PdfSplitChoice<double>? oldValue, PdfSplitChoice<double> newValue)
    {
        if (oldValue is null) return;
        if (Points(CustomWidth, oldValue.Value) is { } width) CustomWidth = Measure(width);
        if (Points(CustomHeight, oldValue.Value) is { } height) CustomHeight = Measure(height);
    }

    /// <summary>The margins keep their size when their unit changes: the figures given are said again in the new unit.</summary>
    partial void OnMarginUnitChanged(PdfSplitChoice<double>? oldValue, PdfSplitChoice<double> newValue)
    {
        if (oldValue is null) return;
        if (MarginPoints(MarginTop, oldValue.Value) is { } top) MarginTop = InUnit(top, newValue.Value);
        if (MarginPoints(MarginBottom, oldValue.Value) is { } bottom) MarginBottom = InUnit(bottom, newValue.Value);
        if (MarginPoints(MarginLeft, oldValue.Value) is { } left) MarginLeft = InUnit(left, newValue.Value);
        if (MarginPoints(MarginRight, oldValue.Value) is { } right) MarginRight = InUnit(right, newValue.Value);
    }

    partial void OnMarginTopChanged(string value) => DrawMargins();

    partial void OnMarginBottomChanged(string value) => DrawMargins();

    partial void OnMarginLeftChanged(string value) => DrawMargins();

    partial void OnMarginRightChanged(string value) => DrawMargins();

    partial void OnMarginAcrossChanged(PdfSplitChoice<PdfMarginAcross> value) => DrawMargins();

    partial void OnMarginDownChanged(PdfSplitChoice<PdfMarginDown> value) => DrawMargins();

    partial void OnMarginsSameScaleChanged(bool value) => DrawMargins();

    private void OpenSheetEdit(PdfSheetEdit edit, bool all)
    {
        AppliesToAll = all;
        SheetEdit = SheetEdits.First(choice => choice.Value == edit);
        IsEditingSheets = true;
        ShowCuts();
        ShowMargins();
    }

    private void EndSheetEdit()
    {
        IsEditingSheets = false;
        ShowCuts();
        ShowMargins();
        _ink.Clear();
        _content.Clear();
    }

    /// <summary>The paper each page is to be set on, as chosen; null while a size of its own is not a size.</summary>
    private PdfPageSizing? Sizing()
    {
        var paper = SizePaper.Value?.Size
                    ?? (Points(CustomWidth, SizeUnit.Value) is { } width && Points(CustomHeight, SizeUnit.Value) is { } height
                        ? new LayoutSize(width, height)
                        : (LayoutSize?)null);
        return paper is { } size ? new PdfPageSizing(size, SizeOrientation.Value, SizeFit.Value) : null;
    }

    /// <summary><paramref name="text"/>, a length in units <paramref name="perPoint"/> to the point, in points; null when it is no length.</summary>
    private static double? Points(string text, double perPoint) =>
        double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out var value)
        && value > 0 && double.IsFinite(value)
            ? value / perPoint
            : null;

    /// <summary><paramref name="points"/> said in the unit chosen, to a tenth.</summary>
    private string Measure(double points) => InUnit(points, SizeUnit.Value);

    /// <summary><paramref name="points"/> said in units <paramref name="perPoint"/> to the point, to a tenth.</summary>
    private static string InUnit(double points, double perPoint) =>
        Math.Round(points * perPoint, 1).ToString(System.Globalization.CultureInfo.CurrentCulture);

    /// <summary><paramref name="text"/>, a margin in units <paramref name="perPoint"/> to the point, in points; null when it is no margin.</summary>
    private static double? MarginPoints(string text, double perPoint) =>
        double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out var value)
        && value >= 0 && double.IsFinite(value)
            ? value / perPoint
            : null;

    /// <summary>The margins as given; null while one of them is not a margin.</summary>
    private PdfMargins? Margins() =>
        MarginPoints(MarginLeft, MarginUnit.Value) is { } left
        && MarginPoints(MarginTop, MarginUnit.Value) is { } top
        && MarginPoints(MarginRight, MarginUnit.Value) is { } right
        && MarginPoints(MarginBottom, MarginUnit.Value) is { } bottom
            ? new PdfMargins(left, top, right, bottom, MarginAcross.Value, MarginDown.Value)
            : null;

    /// <summary>The pages the bar is for, in order: every one, or those selected.</summary>
    private List<int> Targets() => AppliesToAll ? Enumerable.Range(0, Pages.Count).ToList() : SelectedIndices();

    private bool IsTarget(PdfPageThumbnail page) => AppliesToAll || page.IsSelected;

    /// <summary>
    /// Draws the lines the pages would be cut along while a split is set up — on none once it is not — each marked where
    /// its page's artwork crosses it, and has the pages not yet checked checked.
    /// </summary>
    private void ShowCuts()
    {
        _inspecting?.Cancel();
        _inspecting = null;

        var unread = new List<PdfPageThumbnail>();
        for (var i = 0; i < Pages.Count; i++)
        {
            var page = Pages[i];
            if (!IsSplitShown || !IsTarget(page))
            {
                if (page.Cuts.Count > 0) page.Cuts = [];
                continue;
            }

            ShowCuts(page, i);
            if (!_ink.ContainsKey(page.Look)) unread.Add(page);
        }

        if (unread.Count > 0)
        {
            _inspecting = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            CutsInspected = InspectAsync(unread, _inspecting.Token);
        }

        NoteCuts();
    }

    private void ShowCuts(PdfPageThumbnail page, int index) =>
        page.ShowCuts(Cuts(_session.Layout(index, SplitCount.Value, SplitDirection.Value)),
            cut => _ink.TryGetValue(page.Look, out var crossed) && crossed.TryGetValue(cut, out var crosses) && crosses);

    /// <summary>The lines <paramref name="layout"/> cuts a page along.</summary>
    private static IReadOnlyList<PdfPageCut> Cuts(PdfSplitLayout layout) =>
        layout.Cuts().Select(cut => new PdfPageCut(cut.At, cut.Vertical)).ToList();

    /// <summary>
    /// Reads which cuts each of <paramref name="pages"/> has artwork across, from a picture of it, one page at a time.
    /// </summary>
    private async Task InspectAsync(IReadOnlyList<PdfPageThumbnail> pages, CancellationToken ct)
    {
        foreach (var page in pages)
        {
            var drawn = _session.Pages;
            var look = page.Look;
            if (page.Id is not { } id || drawn.IndexOfPage(id) is not { } index || drawn.Look(index) != look) continue;

            IReadOnlyDictionary<PdfPageCut, bool> crossed;
            try
            {
                var size = drawn.Size(index);
                var width = Math.Max(1, (int)Math.Round(InkLongest * size.Width / Math.Max(size.Width, size.Height)));
                crossed = await PdfPagePainter.PaintedAsync(_session, drawn, index, width, ct) is { } picture
                    ? await Task.Run(() => Crossed(picture), ct)
                    : new Dictionary<PdfPageCut, bool>();
            }
            catch (OperationCanceledException)
            {
                return;
            }

            _ink[look] = crossed;
            if (IsSplitShown && IsTarget(page) && Pages.IndexOf(page) is var at and >= 0) ShowCuts(page, at);
            NoteCuts();
        }
    }

    private static IReadOnlyDictionary<PdfPageCut, bool> Crossed(System.Windows.Media.Imaging.BitmapSource picture)
    {
        var ink = PdfInk.Of(picture);
        return EveryCut.ToDictionary(cut => cut, ink.Crosses);
    }

    /// <summary>Says which pages' artwork a cut crosses, and whether any are still being checked.</summary>
    private void NoteCuts()
    {
        var cut = IsSplitShown ? Pages.Where(page => page.Cuts.Count > 0).ToList() : [];
        var crossed = cut.Where(page => page.Cuts.Any(line => line.CrossesInk)).Select(page => page.Number).ToList();
        SplitWarning = crossed.Count > 0 ? Str.Format("Pdf.Split.CrossesFormat", string.Join(", ", crossed)) : string.Empty;
        IsCheckingCuts = cut.Any(page => !_ink.ContainsKey(page.Look));
    }

    /// <summary>
    /// Draws, while margins are set up, the room they leave and where each page's content would go on the pages they are
    /// for — on none once they are not — and has the pages whose content is not yet found looked at.
    /// </summary>
    private void ShowMargins()
    {
        _measuring?.Cancel();
        _measuring = null;

        var unread = IsMarginsShown ? Pages.Where(page => IsTarget(page) && !_content.ContainsKey(page.Look)).ToList() : [];
        if (unread.Count > 0)
        {
            _measuring = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            ContentFound = FindContentAsync(unread, _measuring.Token);
        }

        DrawMargins();
    }

    /// <summary>
    /// Draws the margins' room, and the content placed in it, on every page they are for, as they are now given — every page's
    /// content placed together, since with one scale for all where one goes depends on the rest — and says what they leave.
    /// </summary>
    private void DrawMargins()
    {
        var margins = IsMarginsShown ? Margins() : null;
        var found = new List<(PdfPageThumbnail Page, LayoutRect Content, LayoutSize Paper)>();
        for (var i = 0; i < Pages.Count; i++)
        {
            var page = Pages[i];
            if (margins is not { } given || !IsTarget(page))
            {
                page.ShowMargins(default, null, null);
                continue;
            }

            var paper = _session.PageSize(i);
            page.ShowMargins(paper, given.Room(paper), null);
            if (_content.TryGetValue(page.Look, out var box) && box is { } content) found.Add((page, content, paper));
        }

        if (margins is { } set)
        {
            var placements = set.Placements(found.Select(entry => (entry.Content, entry.Paper)).ToList(), MarginsSameScale);
            for (var at = 0; at < found.Count; at++)
            {
                var (page, content, paper) = found[at];
                page.ShowMargins(paper, set.Room(paper), placements[at], content);
            }
        }

        NoteMargins(margins);
    }

    /// <summary>
    /// Finds where each of <paramref name="pages"/>' content is, from a picture of it, one page at a time — the margins
    /// redrawn as each is found.
    /// </summary>
    private async Task FindContentAsync(IReadOnlyList<PdfPageThumbnail> pages, CancellationToken ct)
    {
        foreach (var page in pages)
        {
            var drawn = _session.Pages;
            var look = page.Look;
            if (page.Id is not { } id || drawn.IndexOfPage(id) is not { } index || drawn.Look(index) != look) continue;

            LayoutRect? box;
            try
            {
                box = await PdfPageContent.FindAsync(_session, drawn, index, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            _content[look] = box;
            DrawMargins();
        }
    }

    /// <summary>
    /// Says which pages margins leave as they are — those with nothing on them, those the margins leave no room on — and
    /// whether any are still being looked at.
    /// </summary>
    private void NoteMargins(PdfMargins? margins)
    {
        var targets = IsMarginsShown ? Pages.Select((page, index) => (page, index)).Where(entry => IsTarget(entry.page)).ToList() : [];
        IsFindingContent = targets.Any(entry => !_content.ContainsKey(entry.page.Look));
        ApplySheetEditCommand.NotifyCanExecuteChanged();

        var notes = new List<string>();
        if (margins is { } given && targets.Any(entry => given.Room(_session.PageSize(entry.index)) is null))
            notes.Add(Str.Get("Pdf.Margins.NoRoom"));
        var blank = targets.Where(entry => _content.TryGetValue(entry.page.Look, out var box) && box is null).Select(entry => entry.page.Number).ToList();
        if (blank.Count > 0)
            notes.Add(Str.Format("Pdf.Margins.BlankFormat", string.Join(", ", blank)));
        MarginsNote = string.Join(" ", notes);
    }

    [RelayCommand]
    private void GoTo(PdfPageThumbnail? page)
    {
        if (page is not null && Pages.IndexOf(page) is var index and >= 0) _goToPage(index + 1);
    }

    public void Dispose()
    {
        _lifetime.Cancel();
        _thumbnails.Dispose();
    }

    private async Task InsertAsync(int gap, bool pictures)
    {
        var folder = Path.GetDirectoryName(_session.Path);
        var paths = await _shell.PickOpenFilesAsync(pictures ? DecodablePictures.Extensions : [".pdf"], folder);
        if (paths.Count == 0) return;

        try
        {
            if (pictures)
                await _session.InsertImagesAsync(gap, paths, _lifetime.Token);
            else
                await _session.InsertPdfsAsync(gap, paths, _lifetime.Token);
        }
        catch (PdfEditRefusedException refused)
        {
            _shell.ShowError(Refusal(refused));
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Makes <paramref name="edit"/>, the reader told why where it is refused.</summary>
    private async Task EditAsync(Func<Task> edit)
    {
        try
        {
            await edit();
        }
        catch (PdfEditRefusedException refused)
        {
            _shell.ShowError(Refusal(refused));
        }
    }

    /// <summary>Why an edit was refused, as the reader is told.</summary>
    internal static string Refusal(PdfEditRefusedException refused)
    {
        var name = Path.GetFileName(refused.Path);
        return refused.Reason switch
        {
            PdfEditRefusal.XfaForm     => Str.Format("Pdf.Edit.XfaFormat", name),
            PdfEditRefusal.NotAPicture => Str.Format("Pdf.Edit.NotAPictureFormat", name),
            PdfEditRefusal.InUse       => Str.Format("Pdf.Edit.InUseFormat", name),
            PdfEditRefusal.Superseded  => Str.Get("Pdf.Edit.Superseded"),
            _                          => Str.Format("Pdf.Edit.UnreadableFormat", name),
        };
    }

    private List<int> SelectedIndices() =>
        Pages.Select((page, index) => (page, index)).Where(entry => entry.page.IsSelected).Select(entry => entry.index).ToList();

    private void OnThumbnailChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PdfPageThumbnail.IsSelected)) Selected();
    }

    private void Selected()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(MergeSummary));
        DeleteSelectedCommand.NotifyCanExecuteChanged();
        BeginSplitCommand.NotifyCanExecuteChanged();
        BeginMergeCommand.NotifyCanExecuteChanged();
        BeginResizeCommand.NotifyCanExecuteChanged();
        BeginMarginsCommand.NotifyCanExecuteChanged();
        BeginSheetEditCommand.NotifyCanExecuteChanged();
        ApplySheetEditCommand.NotifyCanExecuteChanged();
        if (IsSplitShown) ShowCuts();
        if (IsMarginsShown) ShowMargins();
    }
}
