using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Nexaflow.Features.Pdf.Models;
using Nexaflow.Features.Pdf.ViewModels;
using Nexaflow.IO.Documents;
using Nexaflow.Localization;
using Nexaflow.Markdown.Layout.Pdf;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Features.Pdf.Views;

/// <summary>
/// Draws a <see cref="PdfViewModel"/>: the PDF reader tab. What it holds here is only what bindings cannot say — the text surface's
/// own verbs (going to a page, finding, zooming, printing what it shows), which pictures the Pages tab's rows want as they come into
/// view, the menus a right-click on the panel's lists opens for what is under the pointer, and the panel giving the reader room.
/// </summary>
[ViewFor(typeof(PdfViewModel))]
public partial class PdfView : UserControl
{
    /// <summary>How much one press of a zoom button zooms by.</summary>
    private const double ZoomStep = 1.25;

    private const double PanelMinWidth = 220;
    private const double SplitterWidth = 4;

    /// <summary>The line drawn in the gap a right-click between two pages names, while its menu is open.</summary>
    private readonly InsertionMarker _gapMarker = new();

    /// <summary>The panel width to restore: whatever the reader last dragged the splitter to.</summary>
    private GridLength _panelWidth = new(300);

    /// <summary>The panel was closed to give the reader room, not by the reader: it opens again once there is room.</summary>
    private bool _closedForRoom;

    private bool _makingRoom;
    private bool _loaded;
    private PdfViewModel? _model;

    /// <summary>
    /// The page the reader last went to — by a contents row, the page buttons or box, the assistant — which the page box says until the
    /// reader moves the pages themselves: at the end of a document several pages stand on screen at once, and the one asked for is the
    /// one being read.
    /// </summary>
    private int? _wentTo;

    public PdfView()
    {
        InitializeComponent();

        // Copying the pages' text: placed on the clipboard as IO.Documents writes a copy.
        NexaTextSurface.AddCopyingHandler(this, (_, e) => e.Placed = ClipboardRouter.Write(this, ContentClipboard.Payload(e.Copy)));

        // A link to a place in the document the surface follows itself; one out of it is opened.
        Pages.LinkNavigate += (_, e) =>
        {
            Model?.OpenLink(e.Url);
            e.Handled = true;
        };
        Pages.PlaceChanged += (_, _) => FollowPlaceOnceShown();

                // What the reader is zoomed to, as the model is told it.
                Pages.PropertyChanged += (_, e) =>
                {
                    if (e.Property == NexaTextSurface.MagnificationProperty && Model is { } model) model.Zoom = Pages.Magnification;
                };

        // The reader moving the pages themselves — the wheel, the keys, the scroll bar — has the page box follow them again.
        Pages.AddHandler(PointerWheelChangedEvent, (_, _) => _wentTo = null, RoutingStrategies.Tunnel, handledEventsToo: true);
        Pages.AddHandler(PointerPressedEvent, (_, _) => _wentTo = null, RoutingStrategies.Tunnel, handledEventsToo: true);
        Pages.AddHandler(KeyDownEvent, (_, _) => _wentTo = null, RoutingStrategies.Tunnel, handledEventsToo: true);
        Pages.SizeChanged += (_, _) => Model?.OpenPendingPage();
        Pages.GotFocus += (_, _) => AreaMarker.Hide();

        // A click on a row is read once the list has done with it — the list selects on the press — and whatever it did.
        Thumbnails.AddHandler(PointerReleasedEvent, Thumbnail_Released, RoutingStrategies.Bubble, handledEventsToo: true);
        Thumbnails.AddHandler(KeyDownEvent, Thumbnails_KeyDown, RoutingStrategies.Tunnel);
        Thumbnails.AttachedToVisualTree += (_, _) => RealizeShown();
        Thumbnails.DetachedFromVisualTree += (_, _) => UnrealizeShown();
        Contents.AddHandler(PointerReleasedEvent, Contents_Released, RoutingStrategies.Bubble, handledEventsToo: true);
        Contents.AddHandler(KeyDownEvent, Contents_KeyDown, RoutingStrategies.Tunnel);

        // Ctrl+F goes to the find box from anywhere in the tab.
        AddHandler(KeyDownEvent, View_KeyDown, RoutingStrategies.Tunnel);

        // A view too narrow for the panel and the reader — a pane of a split window — gives the reader the room.
        SizeChanged += (_, _) => MakeRoom();
        Loaded += OnLoaded;
    }

    public PdfView(PdfViewModel model) : this() => DataContext = model;

    private PdfViewModel? Model => _model;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (ReferenceEquals(DataContext, _model)) return;

        if (_model is { } was) was.PropertyChanged -= OnModelChanged;
        _model = DataContext as PdfViewModel;
        if (_model is not { } model) return;

        model.NavigateToPage = (page, offsetFromTop) =>
        {
            if (model.PageStart(page - 1) is not { } start || !Pages.ShowOn(start, (offsetFromTop ?? 0) * PdfPageMeasure.DipsPerPoint)) return false;

            _wentTo = page;
            model.CurrentPage = page;
            return true;
        };
        model.FindInPages = FindInPages;
                model.ZoomView = ZoomView;
                model.Zoom = Pages.Magnification;
        model.StepFound = by =>
        {
            _wentTo = null;
            Pages.Step(by);
            return Pages.At;
        };
        model.StopFinding = Pages.Stop;

        // What is printed is the document as the surface shows it, with what it is shown with.
        model.Printable = () => Pages.Printable(model.FileName);

        // An image on a page is edited from the surface's own right-click ribbon.
        Pages.Host = new PdfPageActions(model, Pages, AreaMarker);

        model.PropertyChanged += OnModelChanged;
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PdfViewModel.IsPanelOpen):
                if (!_makingRoom) _closedForRoom = false;   // the reader opened or closed it: theirs from now on
                ApplyPanelWidth();
                break;
            case nameof(PdfViewModel.PageCount): Model?.OpenPendingPage(); break;
            case nameof(PdfViewModel.CurrentPage): RevealCurrentThumbnail(); break;
        }
    }

    private async void OnLoaded(object? sender, RoutedEventArgs e)
    {
        // Loaded comes again on a re-parent (a tab torn off to another window); the document is already read, and the reader's place
        // survives the move.
        if (_loaded || Model is not { } model) return;
        _loaded = true;

        await model.EnsureLoadedAsync();
        Pages.Focus();
    }

    /// <summary>A reading of the page being read waits to be taken, once the pages have been drawn where they now stand.</summary>
    private bool _followQueued;

    /// <summary>
    /// Reads the page being read once the pages are drawn where they now stand: the surface says it moved before it slides what it shows
    /// into place, and what stands where on the screen is only known after.
    /// </summary>
    private void FollowPlaceOnceShown()
    {
        if (_followQueued) return;
        _followQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _followQueued = false;
            FollowPlace();
        }, DispatcherPriority.Background);
    }

    /// <summary>
    /// The page being read, as the pages move: the one gone to, until the reader moves them themselves; else the one the surface shows
    /// from — and the last, once the view stands at the end of a document it scrolls through, where the last page can never reach the top.
    /// </summary>
    private void FollowPlace()
    {
        if (Model is not { } model) return;
        if (_wentTo is { } page)
        {
            model.CurrentPage = page;
            return;
        }

        if (model.PageCount > 1 && AtEnd(model) && !AtStart(model)) model.CurrentPage = model.PageCount;
        else if (Pages.ShownFrom is var shown and >= 0 && model.PageIndexAt(shown) is { } index) model.CurrentPage = index + 1;
    }

    /// <summary>Whether the bottom of the last page stands on screen: nothing of the document is left below it to scroll to.</summary>
    private bool AtEnd(PdfViewModel model) =>
        PageOnScreen(model, fromBottom: true) is var (index, shown) && index == model.PageCount - 1 && shown.Bottom <= Pages.Bounds.Height + 0.5;

    /// <summary>Whether the top of the first page stands on screen: nothing of the document is scrolled past.</summary>
    private bool AtStart(PdfViewModel model) =>
        PageOnScreen(model, fromBottom: false) is var (index, shown) && index == 0 && shown.Top >= -0.5;

    /// <summary>
    /// The page nearest the bottom, or the top, of the view down its middle — what stands there, past the room between pages — and where it
    /// stands on the surface; null where no page is near.
    /// </summary>
    private (int Index, Rect Shown)? PageOnScreen(PdfViewModel model, bool fromBottom)
    {
        var height = Pages.Bounds.Height;
        var across = Pages.Bounds.Width / 2;
        const double Step = 4;
        const double Reach = 160;
        for (var gone = 1.0; gone < Math.Min(Reach, height); gone += Step)
        {
            var at = new Point(across, fromBottom ? height - gone : gone);
            if (Pages.PieceUnder(at, PdfPieceKinds.Page) is var (part, bounds) && model.PageIndexAt(part.Start) is { } index)
                return (index, Pages.FromContent(bounds));
        }

        return null;
    }

    // ── The panel ─────────────────────────────────────────────────────────

    /// <summary>
    /// Gives the panel its column back, or takes the column away entirely: a hidden panel does not give up its column, so the reader
    /// would keep a blank gutter where it was, and the column's least width has to go too.
    /// </summary>
    private void ApplyPanelWidth()
    {
        var panel = Layout.ColumnDefinitions[0];
        var splitter = Layout.ColumnDefinitions[1];
        if (Model?.IsPanelOpen == true)
        {
            panel.MinWidth = PanelMinWidth;
            panel.Width = _panelWidth;
            splitter.Width = new GridLength(SplitterWidth);
        }
        else
        {
            _panelWidth = panel.Width;   // remember where they had dragged it to
            panel.MinWidth = 0;
            panel.Width = new GridLength(0);
            splitter.Width = new GridLength(0);
        }
    }

    /// <summary>
    /// Closes the panel where the view cannot hold it beside the reader at its least, and opens it again once it can: in a pane of a
    /// split window the pages need the room more than the panel does.
    /// </summary>
    private void MakeRoom()
    {
        if (Model is not { } model) return;

        var width = Bounds.Width;
        var reader = Layout.ColumnDefinitions[2].MinWidth;
        if (model.IsPanelOpen && width < PanelMinWidth + SplitterWidth + reader)
        {
            _closedForRoom = true;
            Set(false);
        }
        else if (!model.IsPanelOpen && _closedForRoom && width >= _panelWidth.Value + SplitterWidth + reader)
        {
            _closedForRoom = false;
            Set(true);
        }

        void Set(bool value)
        {
            _makingRoom = true;
            try { model.IsPanelOpen = value; }
            finally { _makingRoom = false; }
        }
    }

    // ── Toolbar ───────────────────────────────────────────────────────────

    private void PreviousPage_Click(object? sender, RoutedEventArgs e) => Model?.GoToPage(Model.CurrentPage - 1);

    private void NextPage_Click(object? sender, RoutedEventArgs e) => Model?.GoToPage(Model.CurrentPage + 1);

    /// <summary>Enter goes to the page typed, Escape gives up; anything not a page of the document puts the box back as it was.</summary>
    private void PageBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (Model is not { } model || e.Key is not (Key.Enter or Key.Escape)) return;
        e.Handled = true;

        if (e.Key == Key.Escape || !int.TryParse(PageBox.Text?.Trim(), out var page) || !model.GoToPage(page))
            PageBox.Text = model.CurrentPage.ToString(CultureInfo.CurrentCulture);

        Pages.Focus();
    }

    private void ZoomOut_Click(object? sender, RoutedEventArgs e) => ZoomView(new PdfZoomRequest(PdfZoomMode.Out));

    private void ZoomIn_Click(object? sender, RoutedEventArgs e) => ZoomView(new PdfZoomRequest(PdfZoomMode.In));

    /// <summary>The page being read made as wide as the view, its room either side included.</summary>
    private void FitWidth_Click(object? sender, RoutedEventArgs e) => ZoomView(new PdfZoomRequest(PdfZoomMode.FitWidth));

    /// <summary>The page being read made as large as the view shows whole.</summary>
    private void FitPage_Click(object? sender, RoutedEventArgs e) => ZoomView(new PdfZoomRequest(PdfZoomMode.FitPage));

    /// <summary>
    /// Zooms the reader as asked — a step in or out, the page being read made as wide as the view or as large as it shows whole, or to a
    /// magnification — by the buttons and by the assistant alike; the magnification it now shows, or null where there is no room to fit to.
    /// </summary>
    private double? ZoomView(PdfZoomRequest request)
    {
        var page = Model?.PageSizeAt(Model.CurrentPage - 1);
        switch (request.Mode)
        {
            case PdfZoomMode.In: Pages.Magnification *= ZoomStep; break;
            case PdfZoomMode.Out: Pages.Magnification /= ZoomStep; break;
            case PdfZoomMode.Factor: Pages.Magnification = request.Factor; break;
            case PdfZoomMode.FitWidth when page is { } wide && Pages.ViewportWidth > 0:
                Pages.Magnification = Pages.ViewportWidth / PdfPageMeasure.Wide(wide);
                break;
            case PdfZoomMode.FitPage when page is { } whole && Pages.ViewportWidth > 0 && Pages.ViewportHeight > 0:
                Pages.Magnification = Math.Min(Pages.ViewportWidth / PdfPageMeasure.Wide(whole), Pages.ViewportHeight / PdfPageMeasure.Tall(whole));
                break;
            default: return null;
        }
        return Pages.Magnification;
    }

    /// <summary>Enter finds the next hit, Shift+Enter the previous; Escape clears the search and returns to the pages.</summary>
    private void FindBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (Model is not { } model) return;
        switch (e.Key)
        {
            case Key.Enter when e.KeyModifiers.HasFlag(KeyModifiers.Shift):
                model.FindPreviousCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Enter:
                model.FindNextCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Escape:
                model.ClearFindCommand.Execute(null);
                Pages.Focus();
                e.Handled = true;
                break;
        }
    }

    /// <summary>Ctrl+F, anywhere in the tab, is the find box, its words chosen to type over.</summary>
    private void View_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.F || e.KeyModifiers != KeyModifiers.Control) return;
        FindBox.Focus();
        FindBox.SelectAll();
        e.Handled = true;
    }

    /// <summary>
    /// Looks for <paramref name="term"/> in the pages as they are drawn, and goes to the first place it is on or after the page being read
    /// — how many places it is, and which of them is looked at.
    /// </summary>
    private (int Count, int At) FindInPages(string term)
    {
        var count = Pages.Find(term);
        if (count > 0 && Model?.PageStart(Model.CurrentPage - 1) is { } from)
        {
            var found = Pages.Found;
            for (var at = 0; at < found.Count; at++)
            {
                if (found[at].Start < from) continue;
                Pages.Step(at - Pages.At);
                break;
            }
        }

        return (count, Pages.At);
    }

    /// <summary>Opens the file in the default PDF application.</summary>
    private async void OpenExternal_Click(object? sender, RoutedEventArgs e)
    {
        if (Model is { } model) await model.OpenExternalAsync();
    }

    /// <summary>The toolbar's sheets button shows the Pages tab, where its command sets up a split, merge, size or margins for every page.</summary>
    private void SheetEdit_Click(object? sender, RoutedEventArgs e)
    {
        if (Model is not { } model) return;
        model.IsPanelOpen = true;
        PagesTab.IsSelected = true;
    }

    // ── Pages tab ─────────────────────────────────────────────────────────

    /// <summary>How wide, in pixels, a page's thumbnail is drawn: its sheet at this screen's scale.</summary>
    private int ThumbnailPixels() =>
        (int)Math.Ceiling(PdfPageThumbnail.SheetBox * (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1));

    /// <summary>A row came into view — first shown, or recycled for another page — and its page's picture is wanted.</summary>
    private void Thumbnail_Prepared(object? sender, ContainerPreparedEventArgs e)
    {
        if (Model is { } model && e.Container.DataContext is PdfPageThumbnail page) model.PagesPanel.Realized(page, ThumbnailPixels());
    }

    /// <summary>A row left view, or is about to show another page: the page it showed is no longer wanted.</summary>
    private void Thumbnail_Clearing(object? sender, ContainerClearingEventArgs e)
    {
        if (Model is { } model && e.Container.DataContext is PdfPageThumbnail page) model.PagesPanel.Unrealized(page);
    }

    /// <summary>The Pages tab shown again: the rows it shows want their pictures.</summary>
    private void RealizeShown()
    {
        if (Model is not { } model) return;
        foreach (var row in Thumbnails.GetRealizedContainers())
            if (row.DataContext is PdfPageThumbnail page) model.PagesPanel.Realized(page, ThumbnailPixels());
    }

    /// <summary>The Pages tab put away: nothing it shows is drawn until it is shown again.</summary>
    private void UnrealizeShown()
    {
        if (Model is not { } model) return;
        foreach (var row in Thumbnails.GetRealizedContainers())
            if (row.DataContext is PdfPageThumbnail page) model.PagesPanel.Unrealized(page);
    }

    /// <summary>A click on a page with no keys held goes to it; a click with Ctrl or Shift only selects.</summary>
    private void Thumbnail_Released(object? sender, PointerReleasedEventArgs e)
    {
        if (Model is not { } model || e.InitialPressMouseButton != MouseButton.Left || e.KeyModifiers != KeyModifiers.None) return;
        if (e.Source is StyledElement hit && PointerMenus.ItemUnder<ListBoxItem>(hit, Thumbnails) is { DataContext: PdfPageThumbnail page })
            model.PagesPanel.GoToCommand.Execute(page);
    }

    /// <summary>
    /// The menu for where the right-click landed: on a page, deleting, splitting, merging, resizing or giving margins to the pages
    /// selected — the page itself, unless it is one of them — and inserting before or after it; between two pages, inserting there, the
    /// gap marked while the menu is open.
    /// </summary>
    private void Thumbnails_ContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        e.Handled = true;
        if (Model is not { } model) return;

        var panel = model.PagesPanel;
        if (!panel.CanEdit || panel.Pages.Count == 0) return;

        var menu = new ContextMenu();
        menu.Closed += (_, _) => _gapMarker.Clear();

        if (e.Source is StyledElement hit && PointerMenus.ItemUnder<ListBoxItem>(hit, Thumbnails) is { DataContext: PdfPageThumbnail page })
        {
            if (!page.IsSelected)
            {
                Thumbnails.Selection.Clear();
                page.IsSelected = true;
            }

            var index = panel.Pages.IndexOf(page);
            var selected = panel.SelectedCount;
            menu.Items.Add(Item(selected == 1 ? Str.Get("Pdf.Menu.DeletePage") : Str.Format("Pdf.Menu.DeletePagesFormat", selected),
                "Pdf_Thumb_Delete", panel.DeleteSelectedCommand, null));
            menu.Items.Add(Item(Str.Get("Pdf.Menu.SplitPages"), "Pdf_Thumb_Split", panel.BeginSplitCommand, null));
            if (selected >= 2) menu.Items.Add(Item(Str.Get("Pdf.Menu.MergePages"), "Pdf_Thumb_Merge", panel.BeginMergeCommand, null));
            menu.Items.Add(Item(Str.Get("Pdf.Menu.SetPageSize"), "Pdf_Thumb_SetSize", panel.BeginResizeCommand, null));
            menu.Items.Add(Item(Str.Get("Pdf.Menu.SetMargins"), "Pdf_Thumb_SetMargins", panel.BeginMarginsCommand, null));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item(Str.Get("Pdf.Menu.InsertImageBefore"), "Pdf_Thumb_InsertImageBefore", panel.InsertImagesAtCommand, index));
            menu.Items.Add(Item(Str.Get("Pdf.Menu.InsertImageAfter"), "Pdf_Thumb_InsertImageAfter", panel.InsertImagesAtCommand, index + 1));
            menu.Items.Add(Item(Str.Get("Pdf.Menu.InsertPdfBefore"), "Pdf_Thumb_InsertPdfBefore", panel.InsertPdfsAtCommand, index));
            menu.Items.Add(Item(Str.Get("Pdf.Menu.InsertPdfAfter"), "Pdf_Thumb_InsertPdfAfter", panel.InsertPdfsAtCommand, index + 1));
            PointerMenus.OpenAt(menu, Thumbnails, page);
            return;
        }

        if (!e.TryGetPosition(Thumbnails, out var at)) return;
        var gap = ItemGaps.GapAt(Thumbnails, at);
        _gapMarker.Show(Thumbnails, gap);
        menu.Items.Add(Item(Str.Get("Pdf.Menu.InsertImageHere"), "Pdf_Gap_InsertImage", panel.InsertImagesAtCommand, gap));
        menu.Items.Add(Item(Str.Get("Pdf.Menu.InsertPdfHere"), "Pdf_Gap_InsertPdf", panel.InsertPdfsAtCommand, gap));
        PointerMenus.OpenAt(menu, Thumbnails, gap);
    }

    /// <summary>Delete deletes the pages selected; Alt+Up and Alt+Down move them a place, together.</summary>
    private void Thumbnails_KeyDown(object? sender, KeyEventArgs e)
    {
        if (Model is not { } model) return;
        var panel = model.PagesPanel;

        if (e.Key == Key.Delete && e.KeyModifiers == KeyModifiers.None)
        {
            if (panel.DeleteSelectedCommand.CanExecute(null)) panel.DeleteSelectedCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.KeyModifiers == KeyModifiers.Alt && e.Key is Key.Up or Key.Down)
        {
            var step = e.Key == Key.Up ? -1 : 1;
            if (panel.MoveSelectionCommand.CanExecute(step)) panel.MoveSelectionCommand.Execute(step);
            if (panel.Pages.FirstOrDefault(page => page.IsSelected) is { } moved) Thumbnails.ScrollIntoView(moved);
            e.Handled = true;
        }
    }

    /// <summary>The page being read, shown in the Pages tab while it is open.</summary>
    private void RevealCurrentThumbnail()
    {
        if (Model is not { } model || !PagesTab.IsSelected) return;
        var pages = model.PagesPanel.Pages;
        if (model.CurrentPage >= 1 && model.CurrentPage <= pages.Count) Thumbnails.ScrollIntoView(pages[model.CurrentPage - 1]);
    }

    // ── Contents tab ──────────────────────────────────────────────────────

    /// <summary>A row that goes somewhere offers the hand that says so; a grouping heading does not.</summary>
    private void Contents_Prepared(object? sender, ContainerPreparedEventArgs e)
    {
        if (e.Container.DataContext is PdfOutlineItem item) e.Container.Classes.Set("jumps", item.CanJump);
    }

    /// <summary>
    /// A click on a row goes to its destination — again, where the reader scrolled away and clicks the same row to come back, which a
    /// selection-driven jump would ignore. A row with no destination is a grouping heading: it still selects and copies.
    /// </summary>
    private void Contents_Released(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton == MouseButton.Left && e.Source is StyledElement hit
            && PointerMenus.ItemUnder<ListBoxItem>(hit, Contents) is { DataContext: PdfOutlineItem item })
            Jump(item);
    }

    /// <summary>Enter goes to the row selected.</summary>
    private void Contents_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Contents.SelectedItem is not PdfOutlineItem item) return;
        Jump(item);
        e.Handled = true;
    }

    private void Jump(PdfOutlineItem item)
    {
        if (item.PageNumber is int page && item.CanJump) Model?.GoToPage(page, item.OffsetFromTop);
    }

    /// <summary>A row's menu: its title copied, with its page or without, or the whole outline.</summary>
    private void Contents_ContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        e.Handled = true;
        if (Model is not { } model || e.Source is not StyledElement hit
            || PointerMenus.ItemUnder<ListBoxItem>(hit, Contents) is not { DataContext: PdfOutlineItem item })
            return;

        var menu = new ContextMenu();
        menu.Items.Add(Item(Str.Get("Pdf.Menu.CopyTitle"), "Pdf_Contents_CopyTitle", model.CopyTextCommand, item.CopyText));
        menu.Items.Add(Item(Str.Get("Pdf.Menu.CopyTitleAndPage"), "Pdf_Contents_CopyTitleAndPage", model.CopyTextCommand, item.CopyWithPage));
        menu.Items.Add(Item(Str.Get("Pdf.Menu.CopyOutline"), "Pdf_Contents_CopyOutline", model.CopyOutlineCommand, null));
        PointerMenus.OpenAt(menu, Contents, item);
    }

    /// <summary>The Properties tab's menu, anywhere on it but a value, whose own menu copies it: every row copied at once.</summary>
    private void Properties_ContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        e.Handled = true;
        if (Model is not { } model || sender is not Control tab) return;

        var menu = new ContextMenu();
        menu.Items.Add(Item(Str.Get("Pdf.Menu.CopyAllProperties"), "Pdf_CopyAllProperties", model.CopyAllPropertiesCommand, null));
        PointerMenus.OpenAt(menu, tab, null);
    }

    private static MenuItem Item(string header, string automationId, System.Windows.Input.ICommand command, object? parameter)
    {
        var item = new MenuItem { Header = header, Command = command, CommandParameter = parameter };
        AutomationProperties.SetAutomationId(item, automationId);
        return item;
    }
}
