using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Nexaflow.Features.Images.Model;
using Nexaflow.Features.Images.ViewModels;
using Nexaflow.Interaction.Viewport;
using Nexaflow.Visuals.Avalonia.Common.Viewport;
using SkiaSharp;

namespace Nexaflow.Features.Images.Views;

/// <summary>
/// The picture a viewer features, on the shared pan/zoom surface. Fitted (<see cref="ImageViewModel.FitToWindow"/>), it fills its room —
/// rendered at that size, so it is drawn sharp — and is fitted again whenever the picture or the room changes shape; zoomed past that by
/// Ctrl+wheel, a pinch or the chips, it is rendered at its own size, so what is magnified is the picture's own pixels, and the fit button
/// or a double-click fits it again. The plain wheel steps through the pictures where <see cref="StepsOnWheel"/> says, and otherwise
/// scrolls the zoomed picture.
/// </summary>
public partial class FeaturedPicture : UserControl
{
    /// <summary>Room left around the fitted picture.</summary>
    private const double FitMargin = 20;

    /// <summary>The closest the picture zooms in: sixteen screen pixels to one of its own.</summary>
    private const double MaxZoom = 16;

    /// <summary>How far one notch of the wheel scrolls a zoomed picture, in DIPs.</summary>
    private const double WheelScroll = 48;

    /// <summary>Whether the plain wheel steps through the pictures always (explore), or only while the picture is fitted (carousel).</summary>
    public static readonly StyledProperty<bool> StepsOnWheelProperty =
        AvaloniaProperty.Register<FeaturedPicture, bool>(nameof(StepsOnWheel));

    private readonly Image _picture = new() { Stretch = Stretch.Fill };
    private readonly Border _frame = new() { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(2) };
    private IFeaturedPicture? _page;
    private SKSize _shown;
    private int _shownIndex = -1;
    private bool _following;

    /// <summary>The picture stopped being fitted because the reader zoomed it, so the view stays where they put it.</summary>
    private bool _readerZoomed;

    public FeaturedPicture()
    {
        InitializeComponent();
        RenderOptions.SetBitmapInterpolationMode(_picture, BitmapInterpolationMode.HighQuality);
        _frame.Child = _picture;
        _frame.Bind(Border.BorderBrushProperty, this.GetResourceObservable("AccentBrush"));
        // The glow round the picture matches its accent border, so it follows the theme.
        _frame.Bind(Border.BoxShadowProperty, this.GetResourceObservable("AccentColor", accent =>
            accent is Color colour ? new BoxShadows(new BoxShadow { Blur = 18, Color = Color.FromArgb(115, colour.R, colour.G, colour.B) }) : default));
        Surface.Content = _frame;
        Surface.MaxScale = MaxZoom;
        Surface.FitUpTo = MaxZoom;

        Surface.ViewChanged += OnViewChanged;
        Host.SizeChanged += (_, _) => { ReportViewport(); Refit(); };
        AddHandler(PointerWheelChangedEvent, OnWheel, RoutingStrategies.Bubble);
        Surface.DoubleTapped += (_, e) =>
        {
            _page?.ToggleFitCommand.Execute(null);
            e.Handled = true;
        };
    }

    public bool StepsOnWheel
    {
        get => GetValue(StepsOnWheelProperty);
        set => SetValue(StepsOnWheelProperty, value);
    }

    /// <summary>Whether the plain wheel zooms the picture rather than stepping — a comparison's pictures, which do not step.</summary>
    public static readonly StyledProperty<bool> ZoomsOnWheelProperty =
        AvaloniaProperty.Register<FeaturedPicture, bool>(nameof(ZoomsOnWheel));

    public bool ZoomsOnWheel
    {
        get => GetValue(ZoomsOnWheelProperty);
        set => SetValue(ZoomsOnWheelProperty, value);
    }

    /// <summary>The surface the picture is drawn on, for a comparison to zoom its pictures together.</summary>
    internal PanZoomSurface PictureSurface => Surface;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Follow(DataContext as IFeaturedPicture);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && change.GetNewValue<bool>()) { ReportViewport(); Refit(); }
        else if (change.Property == ZoomsOnWheelProperty) Surface.ZoomOnPlainWheel = change.GetNewValue<bool>();
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        Follow(DataContext as IFeaturedPicture);
        ReportViewport();
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        Follow(null);
        base.OnUnloaded(e);
    }

    private void Follow(IFeaturedPicture? page)
    {
        if (ReferenceEquals(page, _page)) return;
        if (_page is { } old)
        {
            old.PropertyChanged -= OnPageChanged;
            old.PropertyChanging -= OnPageChanging;
            old.Stage.PropertyChanged -= OnStageChanged;
            old.Stage.FrameShown -= OnFrameShown;
        }
        _page = page;
        _shown = default;
        if (page is null) return;
        page.PropertyChanged += OnPageChanged;
        page.PropertyChanging += OnPageChanging;
        page.Stage.PropertyChanged += OnStageChanged;
        page.Stage.FrameShown += OnFrameShown;
        _picture.Source = page.CurrentImage;
        ShowCanvas();
    }

    private void OnPageChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(IFeaturedPicture.CurrentImage):
                _picture.Source = _page?.CurrentImage;
                break;
            case nameof(IFeaturedPicture.FitToWindow) when !_readerZoomed:
                Refit(force: true, glide: true);
                break;
            case nameof(IFeaturedPicture.Moving):
            Move();
            break;
            case nameof(IFeaturedPicture.Preview):
                Fade.Release();   // the quick look, or the picture it stood in for, is what shows now
                break;
        }
    }

    /// <summary>Another picture is about to be shown, or a quick look to come or go: what is drawn now is held over it, to dissolve.</summary>
    private void OnPageChanging(object? sender, PropertyChangingEventArgs e)
    {
        if (IsEffectivelyVisible && e.PropertyName is nameof(IFeaturedPicture.CurrentIndex) or nameof(IFeaturedPicture.Preview)) Fade.Hold();
    }

    private void OnStageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PictureStage.Canvas)) ShowCanvas();
    }

    /// <summary>A frame was written into the bitmap shown: drawn again, as nothing else tells the picture its pixels moved — and the
    /// picture held over it from before fades away.</summary>
    private void OnFrameShown()
    {
        _picture.InvalidateVisual();
        Fade.Release();
    }

    /// <summary>
    /// Lays the picture out at its own size, in DIPs at the screen's density — whatever size it was rendered at, which is the fitted
    /// size while it is fitted — and puts the view where the mode says when another picture, or the same one turned, is shown.
    /// </summary>
    private void ShowCanvas()
    {
        if (_page?.Stage.Canvas is not { } canvas || canvas.LayoutScale <= 0) return;
        double ppd = PixelsPerDip;
        var natural = new SKSize((float)(canvas.Size.Width / canvas.LayoutScale / ppd), (float)(canvas.Size.Height / canvas.LayoutScale / ppd));
        bool another = _page.CurrentIndex != _shownIndex || Math.Abs(natural.Width - _shown.Width) > 0.5 || Math.Abs(natural.Height - _shown.Height) > 0.5;
        _shown = natural;
        _shownIndex = _page.CurrentIndex;
        _frame.Width = natural.Width;
        _frame.Height = natural.Height;
        Surface.Extent = new CanvasBounds(-FitMargin, -FitMargin, natural.Width + FitMargin, natural.Height + FitMargin);
        if (!another) return;
        Refit(force: true);   // a new picture is shown where it belongs at once: the cross-fade carries the change
        Move();               // and, while a film plays, sets off on its slow move
    }

    /// <summary>Fitted, the picture fills its room again; at its own size, a new picture is shown at 100%. The reader's own switch
    /// between the two glides there (<paramref name="glide"/>); a new picture, or the room changing, lands at once.</summary>
    private void Refit(bool force = false, bool glide = false)
    {
        if (_page is not { } page || _shown.Width <= 0 || Surface.Bounds.Width <= 0) return;
        _following = true;
        try
        {
            if (page.FitToWindow) Surface.FitToContent(glide);
            else if (force) Surface.ActualSize(glide);
        }
        finally
        {
            _following = false;
        }
    }

    /// <summary>
    /// While a film plays, the picture its move is for drifts across the room: landed on the move's first framing, then gliding to its
    /// last over the time the picture shows, the framings worked out for this room's shape. A hand on the picture stops it there.
    /// </summary>
    private void Move()
    {
        if (_page?.Moving is not { } shot || shot.Index != _shownIndex || _shown.Width <= 0 || Surface.Bounds.Width <= 0 || Surface.Bounds.Height <= 0) return;
        double width = Surface.Bounds.Width, height = Surface.Bounds.Height;
        var move = KenBurns.For(_shown.Width, _shown.Height, width / height, shot.Seed);
        _following = true;
        try
        {
            Surface.RestoreView(ViewOf(move.From, width, height));
            Surface.MoveTo(ViewOf(move.To, width, height), shot.Length);
        }
        finally
        {
            _following = false;
        }
    }

    /// <summary>The view that fills the room with <paramref name="part"/> of the picture, whose shape is the room's.</summary>
    private PanZoomView ViewOf(FramedPart part, double width, double height)
    {
        double scale = width / (part.Width * _shown.Width);
        return new PanZoomView(scale, width / 2 - part.CentreX * _shown.Width * scale, height / 2 - part.CentreY * _shown.Height * scale);
    }

    /// <summary>
    /// The reader zoomed: past the fitted size the picture is no longer fitted, so it is rendered at its own size and what the zoom
    /// magnifies is the picture's own pixels.
    /// </summary>
    private void OnViewChanged(object? sender, PanZoomViewChangedEventArgs e)
    {
        if (_following || _page is not { FitToWindow: true } page || Surface.Extent is not { } extent) return;
        var fitted = PanZoomGeometry.Fit(extent, Surface.Bounds.Width, Surface.Bounds.Height, Surface.MinScale, Math.Min(Surface.FitUpTo, Surface.MaxScale));
        if (Math.Abs(e.View.Scale - fitted.Scale) <= fitted.Scale * 0.01) return;
        // The reader's zoom stands: the picture is only no longer fitted, not to be put anywhere else.
        _readerZoomed = true;
        try { page.FitToWindow = false; }
        finally { _readerZoomed = false; }
    }

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if (e.Handled || _page is not { } page || e.Delta.Y == 0 || (e.KeyModifiers & KeyModifiers.Control) != 0) return;
        if (StepsOnWheel || page.FitToWindow)
        {
            if (e.Delta.Y > 0) page.StepPrevious(); else page.StepNext();
        }
        else
        {
            // Zoomed in the carousel: the wheel scrolls the picture, Shift across.
            var view = Surface.View;
            double by = e.Delta.Y * WheelScroll;
            Surface.RestoreView((e.KeyModifiers & KeyModifiers.Shift) != 0 ? view with { X = view.X + by } : view with { Y = view.Y + by });
        }
        e.Handled = true;
    }

    private double PixelsPerDip => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;

    /// <summary>The room the picture is fitted into, and the screen's density, so a fitted picture is rendered for it.</summary>
    private void ReportViewport()
    {
        if (_page is null || !IsVisible || Host.Bounds.Width <= 2 * FitMargin || Host.Bounds.Height <= 2 * FitMargin) return;
        _page.SetViewport(Host.Bounds.Width - 2 * FitMargin, Host.Bounds.Height - 2 * FitMargin, PixelsPerDip);
    }
}
