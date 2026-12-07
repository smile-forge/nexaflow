using System.ComponentModel;
using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.Scratchpad.Models;
using Nexaflow.Features.Scratchpad.Services;
using Nexaflow.Features.Scratchpad.ViewModels;
using Nexaflow.Interaction;
using Nexaflow.Interaction.Viewport;
using Nexaflow.IO.Documents;
using Nexaflow.Localization;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Common.Viewport;
using Nexaflow.Visuals.Avalonia.Text.Surface;

using KeyModifiers = Nexaflow.Interaction.KeyModifiers;

namespace Nexaflow.Features.Scratchpad.Views;

/// <summary>
/// Draws a <see cref="ScratchpadViewModel"/>: the board. What it holds here is what only a view knows — where on the board a point of the
/// window is, at the zoom and pan the reader left it, so a new note, a drop or a paste lands under the pointer or in the middle of what
/// shows; the view kept in the view-model as the reader moves it, and put back when the page is shown again; a "?" search's note brought
/// into the middle of the view; the zoom keys; and the ribbon a note's header asks for. What a drop or a paste comes to is the view-model's.
/// <para>
/// Anything dropped on the board that no note took becomes a note where it was let go. Made once for its page and kept until the page
/// closes, when it lets go of the view-model.
/// </para>
/// </summary>
[ViewFor(typeof(ScratchpadViewModel))]
public partial class ScratchpadView : UserControl, IKeyboardHandler, IDropTarget, IPasteTarget, IDisposable
{
    private ScratchpadViewModel? _model;
    private BoardOverview? _overview;

    /// <summary>Where the board's menu was opened, on the board — where its New and Paste put their note.</summary>
    private BoardPoint _menuAt;

    /// <summary>Where the next paste lands: the point a "Paste as post-it" was asked at, or else the middle of the view.</summary>
    private BoardPoint? _pasteAt;

    public ScratchpadView()
    {
        InitializeComponent();

        // Copying a note's words: placed on the clipboard as IO.Documents writes a copy.
        NexaTextSurface.AddCopyingHandler(this, (_, e) => e.Placed = ContentClipboard.PlaceAsync(ClipboardRouter.ClipboardFor(this), e.Copy));

        Surface.ViewChanged += OnViewChanged;

        // A press on empty board takes the keyboard off whichever note was being written in, so it leaves editing. Ahead of the surface,
        // which takes the press for its pan; a press on a note is the note's, and taking its keyboard would end the edit.
        Surface.AddHandler(PointerPressedEvent, OnBoardPressed, RoutingStrategies.Tunnel);

        // Ahead of the menu, so it knows where it was opened.
        Surface.AddHandler(ContextRequestedEvent, OnBoardMenuAsked, RoutingStrategies.Tunnel);

        AddHandler(PostItControl.RibbonRequestedEvent, OnRibbonRequested);
        Ribbon.AddHandler(Button.ClickEvent, OnRibbonClicked, handledEventsToo: true);

        Loaded += (_, _) => ShowWhereTheReaderLeftIt();
    }

    public ScratchpadView(ScratchpadViewModel model) : this() => DataContext = model;

    private ScratchpadViewModel Model => _model ?? throw new InvalidOperationException("The board is drawn only for a board.");

    private Flyout RibbonFlyout => (Flyout)Resources["NoteRibbon"]!;

    private Control Ribbon => (Control)RibbonFlyout.Content!;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        Release();
        _model = DataContext as ScratchpadViewModel;
        if (_model is null) return;

        _model.PropertyChanged += OnModelChanged;
        _overview = new BoardOverview(Surface, _model.Notes);
        Surface.Overview = _overview;
        if (IsLoaded) ShowWhereTheReaderLeftIt();
    }

    /// <summary>The view where the reader left it, which the view-model remembers — so a page shown again comes back to it, not to the origin.</summary>
    private void ShowWhereTheReaderLeftIt()
    {
        if (_model is not null) Surface.RestoreView(new PanZoomView(_model.Scale, _model.OffsetX, _model.OffsetY));
    }

    private void OnViewChanged(object? sender, PanZoomViewChangedEventArgs e)
    {
        if (_model is null) return;
        _model.Scale   = e.View.Scale;
        _model.OffsetX = e.View.X;
        _model.OffsetY = e.View.Y;
    }

    /// <summary>A "?" search asks for a note to be brought into view: the arithmetic is the view-model's, the size of the view is ours.</summary>
    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ScratchpadViewModel.ScrollToNote) || _model?.ScrollToNote is not { } note) return;

        _model.CenterOnWithViewport(note, Surface.Bounds.Width, Surface.Bounds.Height);
        ShowWhereTheReaderLeftIt();
    }

    private void OnBoardPressed(object? sender, PointerPressedEventArgs e)
    {
        if ((e.Source as Visual)?.FindAncestorOfType<PostItControl>(includeSelf: true) is null) Focus();
    }

    // ── IKeyboardHandler ─────────────────────────────────────────────────
    // The shell hands the active page its keys from the window, and skips it while a text box has the keyboard. Only the board's zoom keys
    // are taken here.

    public bool CanProcessKey(ConsoleKey key, KeyModifiers modifiers)
        => modifiers == KeyModifiers.Control
        && key is ConsoleKey.Add or ConsoleKey.Subtract or ConsoleKey.OemPlus or ConsoleKey.OemMinus or ConsoleKey.D0 or ConsoleKey.NumPad0;

    public bool ProcessKey(ConsoleKey key, KeyModifiers modifiers)
    {
        if (!CanProcessKey(key, modifiers)) return false;

        switch (key)
        {
            case ConsoleKey.Add or ConsoleKey.OemPlus:       Surface.ZoomBy(1.15);                            break;
            case ConsoleKey.Subtract or ConsoleKey.OemMinus: Surface.ZoomBy(1 / 1.15);                        break;
            default:                                         Surface.RestoreView(new PanZoomView(1, 0, 0)); break;
        }
        return true;
    }

    // ── IDropTarget ──────────────────────────────────────────────────────

    public IReadOnlyList<string> AcceptedKinds => DroppedMedia.Kinds;

    public DropOffer? OfferDrop(DropRequest request) => new(DropEffect.Copy, Str.Get("Scratchpad.Drop.CreatePostIt"));

    public Task AcceptDropAsync(DropRequest request)
    {
        Model.AddFromPayload(request.Payload, BoardPointOf(request.At));
        return Task.CompletedTask;
    }

    /// <summary>Where on the board a drop on this page is: under the pointer, or the middle of what shows for one let go over the toolbar or
    /// the status bar.</summary>
    private BoardPoint BoardPointOf(DropPoint at)
    {
        var onSurface = this.TranslatePoint(new Point(at.X, at.Y), Surface);
        return onSurface is { } point && new Rect(Surface.Bounds.Size).Contains(point) ? OnBoard(point) : ViewportCentre();
    }

    // ── IPasteTarget ─────────────────────────────────────────────────────

    public IReadOnlyList<string> PasteKinds => DroppedMedia.Kinds;

    /// <summary>Pasted content becomes notes as a drop does, so an image, a file or a link behaves the same either way.</summary>
    public Task PasteAsync(IDragPayload pasted)
    {
        var at = _pasteAt ?? ViewportCentre();
        _pasteAt = null;
        Model.AddFromPayload(pasted, at);
        return Task.CompletedTask;
    }

    // ── The board's menu ─────────────────────────────────────────────────

    private void OnBoardMenuAsked(object? sender, ContextRequestedEventArgs e)
        => _menuAt = e.TryGetPosition(Surface, out var at) ? OnBoard(at) : ViewportCentre();

    private void CanvasMenu_Opening(object? sender, CancelEventArgs e) => CanvasPasteItem.IsEnabled = ClipboardRouter.CanPaste(Surface);

    private void NewNoteHere_Click(object? sender, RoutedEventArgs e) => Model.AddNote(_menuAt);

    private void PasteHere_Click(object? sender, RoutedEventArgs e)
    {
        _pasteAt = _menuAt;
        if (!ClipboardRouter.Paste(Surface)) _pasteAt = null;
    }

    // ── The toolbar and the zoom ─────────────────────────────────────────

    private void AddNote_Click(object? sender, RoutedEventArgs e) => Model.AddNote(ViewportCentre());

    /// <summary>The board's own fit, not the surface's: a corkboard fits with a margin, and will bring a sparse board up as close as the zoom
    /// allows, where a laid-out diagram never goes past its own size.</summary>
    private void ZoomToFit_Click(object? sender, RoutedEventArgs e)
    {
        Model.ZoomToFitWithViewport(Surface.Bounds.Width, Surface.Bounds.Height);
        ShowWhereTheReaderLeftIt();
    }

    private void ZoomPreset_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && double.TryParse(tag, NumberStyles.Float, CultureInfo.InvariantCulture, out var scale))
            Surface.ZoomTo(scale);
        ZoomLabel.Flyout?.Hide();
    }

    // ── A note's ribbon ──────────────────────────────────────────────────

    /// <summary>The ribbon, for the note that asked for it, beside the pointer: the board's own, so it is drawn level however the note is
    /// turned.</summary>
    private void OnRibbonRequested(object? sender, RoutedEventArgs e)
    {
        if (e.Source is not PostItControl { DataContext: PostItViewModel note } asking) return;

        Ribbon.DataContext = note;
        RibbonFlyout.ShowAt(asking, showAtPointer: true);
        e.Handled = true;
    }

    /// <summary>Every button on the ribbon acts on its note and closes it — closed after the button has run its command, which a button runs
    /// once its click has been told, and which closing the ribbon first would take from under it.</summary>
    private void OnRibbonClicked(object? sender, RoutedEventArgs e) => Dispatcher.UIThread.Post(RibbonFlyout.Hide, DispatcherPriority.Background);

    // ── Board coordinates ────────────────────────────────────────────────

    /// <summary>The point on the board under <paramref name="onSurface"/>, a point on the surface, at the view it now shows.</summary>
    private BoardPoint OnBoard(Point onSurface)
    {
        var view = Surface.View;
        return view.Scale <= 0 ? new BoardPoint(onSurface.X, onSurface.Y)
                               : new BoardPoint((onSurface.X - view.X) / view.Scale, (onSurface.Y - view.Y) / view.Scale);
    }

    private BoardPoint ViewportCentre() => OnBoard(new Point(Surface.Bounds.Width / 2, Surface.Bounds.Height / 2));

    // ── Lifetime ─────────────────────────────────────────────────────────

    private void Release()
    {
        if (_model is not null) _model.PropertyChanged -= OnModelChanged;
        Surface.Overview = null;
        _overview?.Dispose();
        _overview = null;
    }

    /// <summary>The page closed: the view-model lets go of its timers.</summary>
    public void Dispose()
    {
        Release();
        _model?.Dispose();
        _model = null;
    }
}
