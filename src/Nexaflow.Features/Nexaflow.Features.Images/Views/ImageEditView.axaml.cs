using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nexaflow.Features.Images.Editing.Rendering;
using Nexaflow.Features.Images.ViewModels;
using Nexaflow.Interaction.Viewport;
using Nexaflow.Visuals.Avalonia.Common.Viewport;
using SkiaSharp;

namespace Nexaflow.Features.Images.Views;

/// <summary>
/// Artist's editor: the picture and its editing chrome on the shared pan/zoom surface, and the tool panel beside it.
/// </summary>
/// <remarks>
/// The picture is laid out at the size the viewer chose for it (<see cref="EditCanvas.Size"/>) and rendered at the
/// density the zoom asks for, so zooming in sharpens rather than blurs. The surface is refitted when what is shown
/// changes shape — entering or leaving the crop tool, a new crop — and otherwise keeps the reader's pan and zoom.
/// </remarks>
public partial class ImageEditView : UserControl
{
    /// <summary>Room left around the picture when it is fitted.</summary>
    private const double FitMargin = 40;

    /// <summary>The closest the canvas zooms in: sixteen screen pixels to one of the picture's.</summary>
    private const double MaxZoom = 16;

    /// <summary>The checker's tile on screen, in pixels: each square half of it, whatever the zoom.</summary>
    private const double CheckerTile = 16;

    private readonly Image _picture = new() { Stretch = Stretch.Fill };
    // What is see-through in the picture shows as a checkerboard beneath it, rather than as the page behind.
    private readonly Rectangle _checker = new() { IsHitTestVisible = false };
    private DrawingBrush? _checkerBrush;
    // Where the picture clips, tinted over it while the histogram's clip marks ask: the shadows in blue, the highlights in red.
    private readonly Rectangle _shadowClipping = new() { IsHitTestVisible = false, IsVisible = false };
    private readonly Rectangle _highlightClipping = new() { IsHitTestVisible = false, IsVisible = false };
    private readonly EditOverlay _overlay = new();
    private readonly LayerToolsOverlay _layerTools = new();
    private readonly Panel _content = new();
    private ArtistViewModel? _viewer;
    private SKSizeI _contentSize;
    private RenderFrame? _contentFrame;
    private double _zoom;
    private bool _bandDragged;

    public ImageEditView()
    {
        InitializeComponent();
        RenderOptions.SetBitmapInterpolationMode(_picture, BitmapInterpolationMode.HighQuality);
        RenderOptions.SetBitmapInterpolationMode(_shadowClipping, BitmapInterpolationMode.None);
        RenderOptions.SetBitmapInterpolationMode(_highlightClipping, BitmapInterpolationMode.None);
        _shadowClipping.Bind(Shape.FillProperty, this.GetResourceObservable("Swatch.Blue"));
        _highlightClipping.Bind(Shape.FillProperty, this.GetResourceObservable("Swatch.Red"));
        _content.Children.Add(_checker);
        _content.Children.Add(_picture);
        _content.Children.Add(_shadowClipping);
        _content.Children.Add(_highlightClipping);
        _content.Children.Add(_overlay);
        _content.Children.Add(_layerTools);   // over the chrome, taking the pointer only while Paint or Move is out
        Surface.Content = _content;

        Surface.PropertyChanged += (_, e) =>
        {
            if (e.Property == PanZoomSurface.ViewProperty) FollowZoom();
            else if (e.Property == PanZoomSurface.ShownViewProperty) FollowShownZoom();
        };
        CanvasHost.SizeChanged += (_, _) => ReportViewport();
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty) { ReportViewport(); ShowTonesIfSeen(); }
        };

        // A slider drag is one undo step.
        foreach (var panel in new Control[] { ToolPanel, LayersHost })
        {
            panel.AddHandler(Thumb.DragStartedEvent, OnSliderDragStarted);
            panel.AddHandler(Thumb.DragCompletedEvent, OnSliderDragCompleted);
        }

        HistogramGroup.PropertyChanged += (_, e) =>
        {
            if (e.Property == Expander.IsExpandedProperty) ShowTonesIfSeen();
        };
        DepthFocusHost.PointerEntered += (_, _) => ShowWhatIsInFocus();
        DepthFocusHost.PointerExited += (_, _) => ShowWhatIsInFocus();
        foreach (var mark in new[] { ShadowsMark, HighlightsMark })
        {
            mark.PointerEntered += (_, _) => ClipMarkPointed();
            mark.PointerExited += (_, _) => ClipMarkPointed();
        }
        MarkupTextBox.LostFocus += (_, _) => _viewer?.Editor.EndTextEdit();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Attach(DataContext as ArtistViewModel);
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        Attach(DataContext as ArtistViewModel);
        ReportViewport();
        ShowTonesIfSeen();
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        if (_viewer is { } viewer) viewer.Tones.IsShown = false;
        base.OnUnloaded(e);
    }

    /// <summary>Lets go of the view-model: the page is closing.</summary>
    public void Detach() => Attach(null);

    private void Attach(ArtistViewModel? viewer)
    {
        if (ReferenceEquals(viewer, _viewer)) return;
        if (_viewer is { } old)
        {
            old.PropertyChanged -= OnViewerChanged;
            old.Stage.FrameShown -= OnFrameShown;
            old.Editor.PropertyChanged -= OnEditorChanged;
            old.Editor.TextEditRequested -= FocusMarkupText;
            old.Tones.PropertyChanged -= OnTonesChanged;
            old.Tones.IsShown = false;
            _overlay.Detach();
            _layerTools.Detach();
        }
        _viewer = viewer;
        if (viewer is null) return;

        viewer.PropertyChanged += OnViewerChanged;
        viewer.Stage.FrameShown += OnFrameShown;
        viewer.Editor.PropertyChanged += OnEditorChanged;
        viewer.Editor.TextEditRequested += FocusMarkupText;
        viewer.Tones.PropertyChanged += OnTonesChanged;
        ShowTonesIfSeen();
        ShowClipping(viewer.Tones);
        _overlay.Attach(viewer);
        _layerTools.Attach(viewer);
        _picture.Source = viewer.CurrentImage;
        if (viewer.Canvas is { } canvas) ShowCanvas(canvas);
    }

    private void OnViewerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_viewer is null) return;
        switch (e.PropertyName)
        {
            case nameof(ArtistViewModel.CurrentImage):
                _picture.Source = _viewer.CurrentImage;
                break;
            case nameof(ArtistViewModel.Canvas) when _viewer.Canvas is { } canvas && _viewer.IsEditing:
                ShowCanvas(canvas);
                break;
            case nameof(ArtistViewModel.IsEditing) when _viewer.IsEditing:
                ReportViewport();
                break;
        }
    }

    private void OnEditorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ImageEditorViewModel.IsAdjustTool) or nameof(ImageEditorViewModel.Tool) or "") ShowTonesIfSeen();
    }

    /// <summary>A frame was written into the bitmap shown: drawn again, as nothing else tells the picture its pixels moved.</summary>
    private void OnFrameShown() => _picture.InvalidateVisual();

    /// <summary>Lays the picture out at the size it was rendered for; refits only when that changed shape.</summary>
    private void ShowCanvas(EditCanvas canvas)
    {
        bool sameShape = canvas.Size == _contentSize && canvas.Frame == _contentFrame;
        _contentSize  = canvas.Size;
        _contentFrame = canvas.Frame;
        _content.Width  = canvas.Size.Width;
        _content.Height = canvas.Size.Height;
        // The picture is laid out at LayoutScale of its own pixels to a screen unit: 1:1 and the readout count its pixels on screen.
        Surface.NaturalScale = 1 / (canvas.LayoutScale * PixelsPerDip);
        Surface.MaxScale     = Surface.NaturalScale * MaxZoom;
        // A picture smaller than the window is fitted to it as a larger one is — a logo taken from a document is worked on at a
        // size it can be seen at — as far as the zoom goes.
        Surface.FitUpTo      = Surface.MaxScale;
        if (!sameShape)
        {
            Surface.Extent = new CanvasBounds(0, 0, canvas.Size.Width, canvas.Size.Height);
            Surface.FitToContent();
        }
        _overlay.InvalidateVisual();
    }

    private double PixelsPerDip => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;

    private void ReportViewport()
    {
        if (_viewer is null || !IsVisible || CanvasHost.Bounds.Width <= FitMargin || CanvasHost.Bounds.Height <= FitMargin) return;
        _viewer.SetViewport(CanvasHost.Bounds.Width - FitMargin, CanvasHost.Bounds.Height - FitMargin, PixelsPerDip);
    }

    /// <summary>
    /// The zoom the reader asked for decides the resolution the picture is rendered at, so it is ready when the glide lands; what is
    /// drawn over the picture at screen size — the overlays' handles and lines, the checkerboard's tiles — follows the zoom on screen
    /// (<see cref="FollowShownZoom"/>), so it never runs ahead of the picture it marks.
    /// </summary>
    private void FollowZoom()
    {
        double zoom = Surface.View.Scale;
        if (zoom <= 0 || Math.Abs(zoom - _zoom) < 0.001) return;
        _zoom = zoom;
        _viewer?.SetEditZoom(zoom);
    }

    /// <summary>The zoom as drawn, frame by frame while it glides: the size of everything drawn over the picture at screen size.</summary>
    private void FollowShownZoom()
    {
        double zoom = Surface.ShownView.Scale;
        if (zoom <= 0) return;
        if (Checker() is { } checker) checker.DestinationRect = new RelativeRect(0, 0, CheckerTile / zoom, CheckerTile / zoom, RelativeUnit.Absolute);
        _overlay.Zoom = zoom;
        _layerTools.Zoom = zoom;
    }

    /// <summary>The checker behind the picture: the theme's, tiled at its own size for this canvas.</summary>
    private DrawingBrush? Checker()
    {
        if (_checkerBrush is not null) return _checkerBrush;
        if (!this.TryFindResource("TransparencyChecker", ActualThemeVariant, out var found) || found is not DrawingBrush theme) return null;
        _checkerBrush = new DrawingBrush(theme.Drawing!) { TileMode = TileMode.Tile, Stretch = Stretch.None, SourceRect = theme.SourceRect };
        _checker.Fill = _checkerBrush;
        return _checkerBrush;
    }

    // ── A slider drag is one undo step ──────────────────────────────────────

    private void OnSliderDragStarted(object? sender, VectorEventArgs e)
    {
        _viewer?.Editor.BeginGesture();
        if (IsWithin(e.Source, StraightenSlider)) _overlay.ShowAlignmentGrid = true;
        if (IsWithin(e.Source, DepthFocusBand))
        {
            _bandDragged = true;
            ShowWhatIsInFocus();
        }
    }

    private void OnSliderDragCompleted(object? sender, VectorEventArgs e)
    {
        _overlay.ShowAlignmentGrid = false;
        _viewer?.Editor.EndGesture();
        _bandDragged = false;
        ShowWhatIsInFocus();
    }

    /// <summary>The band kept sharp pointed at, dragged or left: what it keeps sharp shows on the picture while it is pointed at or dragged.</summary>
    private void ShowWhatIsInFocus()
    {
        if (_viewer is { } viewer) viewer.Depth.ShowsInFocus = DepthFocusHost.IsPointerOver || _bandDragged;
    }

    private static bool IsWithin(object? source, Visual ancestor) =>
        source is Visual visual && (ReferenceEquals(visual, ancestor) || ancestor.IsVisualAncestorOf(visual));

    // ── The histogram ───────────────────────────────────────────────────────

    /// <summary>
    /// Frames' tones are read only while the histogram is seen: the Adjust tool out, its group open, the editor on screen — folded,
    /// another tool, the tab hidden, and none is read.
    /// </summary>
    private void ShowTonesIfSeen()
    {
        if (_viewer is not { } viewer) return;
        viewer.Tones.IsShown = IsLoaded && IsVisible && viewer.Editor.IsAdjustTool && HistogramGroup.IsExpanded;
    }

    /// <summary>A clip mark pointed at or left: its end's clipping is tinted on the picture while it is pointed at.</summary>
    private void ClipMarkPointed()
    {
        if (_viewer is not { } viewer) return;
        viewer.Tones.PointsAtShadows = ShadowsMark.IsPointerOver;
        viewer.Tones.PointsAtHighlights = HighlightsMark.IsPointerOver;
    }

    private void OnTonesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is PictureTones tones) ShowClipping(tones);
    }

    /// <summary>The clipping tints follow what the histogram asks and what the frame on screen marked — the masks written in place, so
    /// they are drawn again with each reading.</summary>
    private void ShowClipping(PictureTones tones)
    {
        Tint(_shadowClipping, tones.ShadowMask, tones.ShowsShadows);
        Tint(_highlightClipping, tones.HighlightMask, tones.ShowsHighlights);
    }

    private static void Tint(Rectangle tint, Bitmap? mask, bool shows)
    {
        if (mask is not null && (tint.OpacityMask as ImageBrush)?.Source != mask) tint.OpacityMask = new ImageBrush(mask) { Stretch = Stretch.Fill };
        tint.IsVisible = shows && mask is not null;
        if (tint.IsVisible) tint.InvalidateVisual();
    }

    // ── Text annotations ────────────────────────────────────────────────────

    /// <summary>A new text annotation was placed: its words are typed in the panel, so the panel's box takes the keyboard once it
    /// has been laid out.</summary>
    private void FocusMarkupText() => Dispatcher.UIThread.Post(() => MarkupTextBox.Focus(), DispatcherPriority.Loaded);
}
