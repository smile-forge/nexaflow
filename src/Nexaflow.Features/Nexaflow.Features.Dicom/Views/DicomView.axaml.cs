using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Nexaflow.Features.Common;
using Nexaflow.Features.Dicom.Models;
using Nexaflow.Features.Dicom.ViewModels;
using Nexaflow.Interaction.Viewport;
using Nexaflow.Visuals.Avalonia.Common.Layout;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

using KeyModifiers = Nexaflow.Interaction.KeyModifiers;

namespace Nexaflow.Features.Dicom.Views;

/// <summary>
/// Draws a <see cref="DicomViewModel"/>: the DICOM viewer tab. The gestures on the image are the shared pan/zoom surface's — a drag pans,
/// Ctrl+wheel or a pinch zooms about the pointer — and what is this page's own is held here: a press with a measuring tool armed places
/// a point rather than starting a pan, a right-drag sets the window and level, a plain wheel steps the series, the pointer feeds the
/// probe and the preview of the shape being drawn, and a double-click fits the image again. A new image is fitted to the stage; the
/// keyboard steps the series and the frames (<see cref="IKeyboardHandler"/>).
/// <para>
/// Made once for its page and kept, moved between panes and windows, until the page closes; the view-model is let go of when the shell
/// lets go of this.
/// </para>
/// </summary>
[ViewFor(typeof(DicomViewModel))]
public partial class DicomView : UserControl, IKeyboardHandler, IDisposable
{
    private const double DefaultDrawerWidth = 340;

    private DicomViewModel? _page;
    private double _drawerWidth = DefaultDrawerWidth;

    /// <summary>The size of the image the surface was last fitted to: a frame of the same size (another frame, another window, the
    /// next slice) keeps the reader's view; a new size is fitted.</summary>
    private PixelSize _fitted;

    /// <summary>The image is shown fitted and the reader has not zoomed or panned since: a stage that changes size — the drawer
    /// opening, the window resized — fits it again, rather than leaving it off to one side.</summary>
    private bool _keepFitted = true;

    /// <summary>The view is being moved by this page's own fit, which is not the reader's choice.</summary>
    private bool _fitting;

    // A right-drag setting the window: where it started, and the window it started from.
    private bool _windowing;
    private Point _windowFrom;
    private double _widthFrom, _centerFrom;

    public DicomView() => InitializeComponent();

    internal DicomView(DicomViewModel page) : this()
    {
        _page       = page;
        DataContext = page;
        page.PropertyChanged += OnPageChanged;

        // Ahead of the surface's own handling, so a press that places a point or starts a window drag is never also a pan.
        Surface.AddHandler(PointerPressedEvent, OnStagePressed, RoutingStrategies.Tunnel);
        Surface.AddHandler(PointerMovedEvent, OnStageMoved, RoutingStrategies.Tunnel);
        Surface.AddHandler(PointerReleasedEvent, OnStageReleased, RoutingStrategies.Tunnel);
        Surface.PointerCaptureLost += (_, _) => _windowing = false;
        Surface.PointerWheelChanged += OnStageWheel;
        Surface.PointerExited += OnStageExited;
        Surface.ViewChanged += (_, _) => { if (!_fitting) _keepFitted = false; };
        Surface.SizeChanged += (_, _) => { if (_keepFitted && _page?.CurrentBitmap is not null) Fit(glide: false); };

        ShowFrame();
        ApplyDrawer();
    }

    /// <summary>The page closed: the view-model stops its reads and lets go of its frame and its reports.</summary>
    public void Dispose()
    {
        if (_page is null) return;
        _page.PropertyChanged -= OnPageChanged;
        _page.Dispose();
        _page = null;
        GC.SuppressFinalize(this);
    }

    // The page is on screen while its view is in the window: the shell hosts only the shown pages.
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        // 1:1 is the image's own pixels on the screen's, so the readout says 100% there, whatever the display's scaling.
        Surface.NaturalScale = 1 / (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
        _page?.OnActivated();
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        _page?.OnDeactivated();
        base.OnUnloaded(e);
    }

    private void OnPageChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(DicomViewModel.CurrentBitmap): ShowFrame(); break;
            case nameof(DicomViewModel.TagsOpen): ApplyDrawer(); break;
        }
    }

    // ── The frame ─────────────────────────────────────────────────────────

    /// <summary>A frame of a new size is fitted to the stage; one of the size already shown keeps the view the reader has.</summary>
    private void ShowFrame()
    {
        if (_page?.CurrentBitmap is not { } frame || frame.PixelSize == _fitted) return;
        _fitted = frame.PixelSize;
        Surface.Extent = new CanvasBounds(0, 0, frame.PixelSize.Width, frame.PixelSize.Height);
        Fit(glide: false);   // a new image is shown fitted, not zoomed into place
    }

    private void OnFit(object? sender, RoutedEventArgs e) => Fit(glide: true);

    private void OnActualSize(object? sender, RoutedEventArgs e) => Surface.ActualSize();

    /// <summary>
    /// The image fitted to the stage — and kept fitted as the stage changes size, until the reader zooms or pans. The reader's own Fit
    /// glides there, as any stepped zoom does; a new image, or a stage that changed size, is fitted at once.
    /// </summary>
    private void Fit(bool glide)
    {
        _fitting = true;
        try
        {
            Surface.FitToContent(glide);
        }
        finally
        {
            _fitting = false;
        }
        _keepFitted = true;
    }

    /// <summary>A point on the stage in the image's pixels, through the view the surface is drawn at — what is under the pointer.</summary>
    private ImagePoint OnImage(Point onStage)
    {
        var view = Surface.ShownView;
        return view.Scale > 0 ? new ImagePoint((onStage.X - view.X) / view.Scale, (onStage.Y - view.Y) / view.Scale)
                              : new ImagePoint(onStage.X, onStage.Y);
    }

    // ── The pointer over the image ────────────────────────────────────────

    private void OnStagePressed(object? sender, PointerPressedEventArgs e)
    {
        if (_page is not { HasImage: true } page) return;
        Stage.Focus();

        var point = e.GetCurrentPoint(Surface);
        if (point.Properties.IsRightButtonPressed)
        {
            // Right-drag: sideways sets the width, up and down the level.
            _windowing  = true;
            _windowFrom = point.Position;
            (_widthFrom, _centerFrom) = (page.WindowWidth, page.WindowCenter);
            e.Pointer.Capture(Surface);
            e.Handled = true;
            return;
        }

        if (!point.Properties.IsLeftButtonPressed) return;
        if (page.Measure.IsAnnotating)
        {
            page.Measure.Place(OnImage(point.Position));
            e.Handled = true;
        }
        else if (e.ClickCount == 2)
        {
            Fit(glide: true);
            e.Handled = true;
        }
    }

    private void OnStageMoved(object? sender, PointerEventArgs e)
    {
        if (_page is not { } page) return;
        var at = e.GetPosition(Surface);

        if (_windowing)
        {
            // Up brightens, so a drag up lowers the centre.
            page.SetWindow(_widthFrom + (at.X - _windowFrom.X), _centerFrom - (at.Y - _windowFrom.Y));
            e.Handled = true;
            return;
        }

        var onImage = OnImage(at);
        if (page.Measure.ActiveTool == MeasurementTool.Probe) page.ProbeAt(onImage);
        Overlay.Preview = page.Measure.IsDrawing ? onImage : null;
    }

    private void OnStageReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_windowing || e.InitialPressMouseButton != MouseButton.Right) return;
        _windowing = false;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    /// <summary>A plain wheel steps through the series stack — up to the previous slice — and the view is kept; Ctrl+wheel is the
    /// surface's zoom, and has already been taken.</summary>
    private void OnStageWheel(object? sender, PointerWheelEventArgs e)
    {
        if (e.Handled || _page is not { HasImage: true } page || e.Delta.Y == 0) return;
        page.StepImage(e.Delta.Y > 0 ? -1 : 1);
        e.Handled = true;
    }

    private void OnStageExited(object? sender, PointerEventArgs e)
    {
        _page?.ClearProbe();
        Overlay.Preview = null;
    }

    // ── The keyboard ──────────────────────────────────────────────────────
    // The shell hands the active page its keys from the window, before any control below, and skips it while a text box has the
    // keyboard. The stepping keys are the image's only while the tree, a slider or a button does not have the keyboard — the tree's
    // arrows move through the study themselves.

    public bool CanProcessKey(ConsoleKey key, KeyModifiers modifiers) => ActionFor(key, modifiers) is not null;

    public bool ProcessKey(ConsoleKey key, KeyModifiers modifiers)
    {
        if (ActionFor(key, modifiers) is not { } action) return false;
        action();
        return true;
    }

    private Action? ActionFor(ConsoleKey key, KeyModifiers modifiers)
    {
        if (_page is not { } page || modifiers != KeyModifiers.None) return null;
        var steps = page.HasImage && !AnotherControlHasTheKeyboard();
        return key switch
        {
            ConsoleKey.Escape when page.Measure.IsDrawing => () => page.Measure.CancelPending(),
            ConsoleKey.Escape when page.Measure.ActiveTool != MeasurementTool.None => () => page.Measure.ActiveTool = MeasurementTool.None,
            ConsoleKey.UpArrow or ConsoleKey.PageUp when steps => () => page.StepImage(-1),
            ConsoleKey.DownArrow or ConsoleKey.PageDown when steps => () => page.StepImage(1),
            ConsoleKey.Home when steps => () => page.StepImage(int.MinValue),
            ConsoleKey.End when steps => () => page.StepImage(int.MaxValue),
            ConsoleKey.LeftArrow when steps && page.MultiFrame => () => page.PrevFrameCommand.Execute(null),
            ConsoleKey.RightArrow when steps && page.MultiFrame => () => page.NextFrameCommand.Execute(null),
            ConsoleKey.Spacebar when steps && page.MultiFrame => () => page.ToggleCineCommand.Execute(null),
            ConsoleKey.I when page.HasImage => () => page.Invert = !page.Invert,
            ConsoleKey.F when page.HasImage => () => Fit(glide: true),
            _ => null,
        };
    }

    /// <summary>Whether a control of this page that uses the stepping keys itself — the tree, a slider, a button — has the keyboard.</summary>
    private bool AnotherControlHasTheKeyboard()
    {
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is not Visual focused) return false;
        if (ReferenceEquals(focused, Stage) || !this.IsVisualAncestorOf(focused)) return false;
        return true;
    }

    // ── The tree ──────────────────────────────────────────────────────────

    /// <summary>The image the page went to — the wheel's next slice, the assistant's choice — is brought into view in the tree.</summary>
    private void OnTreeSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_page is { SelectedNode: { } node } page && TrailTo(page.Patients, node) is { } trail)
            VirtualTreeScroll.BringIntoView(Tree, trail);
    }

    /// <summary>The nodes from a root down to <paramref name="node"/>, as the tree's rows nest; null when it is not in the tree.</summary>
    private static List<object>? TrailTo(IEnumerable<DicomNode> level, DicomNode node)
    {
        foreach (var candidate in level)
        {
            if (ReferenceEquals(candidate, node)) return [candidate];
            if (TrailTo(candidate.Children, node) is { } below)
            {
                below.Insert(0, candidate);
                return below;
            }
        }
        return null;
    }

    // ── The drawer ────────────────────────────────────────────────────────

    /// <summary>Closing the drawer remembers how wide it had been dragged.</summary>
    private void ApplyDrawer()
    {
        if (_page is null) return;
        var drawer = ImagePanes.ColumnDefinitions[2];
        if (!_page.TagsOpen && drawer.ActualWidth > 40) _drawerWidth = drawer.ActualWidth;
        drawer.Width = new GridLength(_page.TagsOpen ? _drawerWidth : 0);
    }

    // ── A tag's menu ──────────────────────────────────────────────────────

    private static DicomTagItem? TagOf(object? sender) => (sender as Control)?.DataContext as DicomTagItem;

    private void OnCopyTagValue(object? sender, RoutedEventArgs e) => _page?.CopyTagValueCommand.Execute(TagOf(sender));

    private void OnCopyTagName(object? sender, RoutedEventArgs e) => _page?.CopyTagNameCommand.Execute(TagOf(sender));

    private void OnCopyTagId(object? sender, RoutedEventArgs e) => _page?.CopyTagIdCommand.Execute(TagOf(sender));

    private void OnCopyTagRow(object? sender, RoutedEventArgs e) => _page?.CopyTagRowCommand.Execute(TagOf(sender));
}
