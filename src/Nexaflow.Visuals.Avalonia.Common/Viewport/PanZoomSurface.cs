using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Nexaflow.Interaction.Viewport;

namespace Nexaflow.Visuals.Avalonia.Common.Viewport;

/// <summary>
/// Which corner the overview sits in. Bottom-right is the default and the one to reach for; a surface moves it only when
/// something else already owns that corner — the scratchpad's recycle-bin panel slides in over the right-hand edge, so its board
/// keeps the overview top-left.
/// </summary>
public enum MiniMapCorner { BottomRight, BottomLeft, TopRight, TopLeft }

/// <summary>Raised when a <see cref="PanZoomSurface"/>'s view is moved by its reader or its host.</summary>
public sealed class PanZoomViewChangedEventArgs(RoutedEvent routedEvent, PanZoomView view) : RoutedEventArgs(routedEvent)
{
    /// <summary>Where the view now stands.</summary>
    public PanZoomView View { get; } = view;
}

/// <summary>
/// A window onto content bigger than the space it has: drag to pan, wheel or pinch to zoom about the pointer, the zoom readout
/// with −/+/Fit/1:1 chips, and an overview of the whole thing in a corner while some of it is off screen. Its look is
/// <c>Themes/Generic.axaml</c>'s, in the theme's tokens, so a live theme switch retints it.
/// <para>
/// The content is the control's own: it is laid out at its own size and moved by a transform from its top-left corner, and by
/// default the extent pan, zoom and the overview are reckoned against is that size, at the origin, followed as the content lays
/// itself out again — what a diagram written at whatever size it came to wants. Content that has no size of its own — a board of
/// scattered notes, whose bounds move as the notes do and whose origin is wherever they were dragged, negative included — has its
/// host say where it is with <see cref="Extent"/>.
/// </para>
/// <para>
/// Panning is always available, at any zoom: a gesture that comes and goes with whether the content happens to overflow is one
/// the reader cannot learn. A press that wanders less than a few pixels is a click on the content, not a pan, and the pointer is
/// only taken once it is a pan, so whatever the content does with a click still happens. The middle button pans from anywhere at
/// once — there is nothing else it could mean.
/// </para>
/// <para>
/// A zoom the reader asks for by a step — the wheel, a chip, Fit, 1:1 — glides there over <see cref="GlideDuration"/>, so the
/// eye follows where it went; one that follows the hand — a pinch, a drag, the overview — and a view a host restores land at once.
/// <see cref="View"/> is where the view is going from the moment it is asked, so nothing reckoning with it waits on the glide;
/// <see cref="ShownView"/> is where it is drawn, frame by frame, for whatever is drawn over the content to stay on it.
/// </para>
/// <para>
/// The view the surface picks for itself — the fit on first layout, or once its content arrives — is not reported; one the reader
/// or the host moves it to raises <see cref="ViewChanged"/>, so a host remembering where its reader was does not mistake the
/// default for a choice and "restore" it instead of fitting the next thing it is shown.
/// </para>
/// </summary>
[TemplatePart(ContentPresenterPart, typeof(ContentPresenter))]
[TemplatePart(OverviewPart, typeof(PanZoomOverview))]
[TemplatePart(ZoomOutPart, typeof(Button))]
[TemplatePart(ZoomInPart, typeof(Button))]
[TemplatePart(FitPart, typeof(Button))]
[TemplatePart(ActualSizePart, typeof(Button))]
[PseudoClasses(OverviewShown, CornerBottomLeft, CornerTopRight, CornerTopLeft)]
public class PanZoomSurface : ContentControl
{
    public const string ContentPresenterPart = "PART_ContentPresenter";
    public const string OverviewPart = "PART_Overview";
    public const string ZoomOutPart = "PART_ZoomOut";
    public const string ZoomInPart = "PART_ZoomIn";
    public const string FitPart = "PART_Fit";
    public const string ActualSizePart = "PART_ActualSize";

    private const string OverviewShown = ":overview";
    private const string CornerBottomLeft = ":bottomleft";
    private const string CornerTopRight = ":topright";
    private const string CornerTopLeft = ":topleft";

    /// <summary>A press that wanders less than this is a click, not a pan. Without the dead zone every click on something the
    /// content did not claim — a note's body, a collage card — nudges the whole surface a pixel or two sideways.</summary>
    private const double PanDeadZone = 3;

    /// <summary>One notch of the wheel, and one press of a chip.</summary>
    private const double WheelStep = 1.15, ChipStep = 1.25;

    /// <summary>How far below the top edge 1:1 puts the content's top.</summary>
    private const double ActualSizeTop = 8;

    /// <summary>The smallest zoom. It matters for a big diagram: without it, a fit on something enormous gives a scale at which
    /// nothing is legible anyway.</summary>
    public static readonly StyledProperty<double> MinScaleProperty =
        AvaloniaProperty.Register<PanZoomSurface, double>(nameof(MinScale), 0.1);

    /// <summary>The largest zoom, which bounds every zoom a fit included.</summary>
    public static readonly StyledProperty<double> MaxScaleProperty =
        AvaloniaProperty.Register<PanZoomSurface, double>(nameof(MaxScale), 4.0);

    /// <summary>
    /// The largest scale a fit makes the content. 1, the default, so content smaller than the viewport keeps its own size: a
    /// four-node diagram blown up to fill the panel looks broken, not helpful. A host whose content is a picture to work on gives
    /// more — up to <see cref="MaxScale"/> — so a small picture fills its window as far as the zoom allows.
    /// </summary>
    public static readonly StyledProperty<double> FitUpToProperty =
        AvaloniaProperty.Register<PanZoomSurface, double>(nameof(FitUpTo), 1.0);

    /// <summary>
    /// The scale at which the content shows at its own size: what the readout calls 100% and what 1:1 goes to. 1, the default,
    /// for content laid out at its own size; a host that lays out a rendering of something larger or smaller — a picture drawn to
    /// fit the window — gives the scale that shows that thing pixel for pixel, so the reader is told the zoom of the picture.
    /// </summary>
    public static readonly StyledProperty<double> NaturalScaleProperty =
        AvaloniaProperty.Register<PanZoomSurface, double>(nameof(NaturalScale), 1.0, validate: scale => scale > 0);

    /// <summary>
    /// False, the default, leaves a plain wheel to scroll whatever page the surface sits on, and only Ctrl+wheel zooms. A surface
    /// that owns its whole viewport — a canvas tab rather than a block inside a document — sets it.
    /// </summary>
    public static readonly StyledProperty<bool> ZoomOnPlainWheelProperty =
        AvaloniaProperty.Register<PanZoomSurface, bool>(nameof(ZoomOnPlainWheel));

    /// <summary>
    /// The readout and its −/+/Fit/1:1 chips. A host that already shows the zoom in its own chrome — a status-bar percentage, a
    /// Fit toolbar button — turns them off and drives the surface from there, rather than showing two sets of the same controls.
    /// </summary>
    public static readonly StyledProperty<bool> ShowZoomChromeProperty =
        AvaloniaProperty.Register<PanZoomSurface, bool>(nameof(ShowZoomChrome), true);

    /// <summary>
    /// How long a stepped zoom glides to where it was asked to go. Zero lands every view at once — for a host whose content must
    /// stand still under a gesture of its own.
    /// </summary>
    public static readonly StyledProperty<TimeSpan> GlideDurationProperty =
        AvaloniaProperty.Register<PanZoomSurface, TimeSpan>(nameof(GlideDuration), TimeSpan.FromMilliseconds(180));

    /// <summary>Which corner the overview sits in.</summary>
    public static readonly StyledProperty<MiniMapCorner> MiniMapCornerProperty =
        AvaloniaProperty.Register<PanZoomSurface, MiniMapCorner>(nameof(MiniMapCorner));

    /// <summary>
    /// The extent pan, zoom and the overview are reckoned against, in the content's own coordinates, for content with no size of
    /// its own. Null, the default, is the content's laid-out size at the origin. Changing it redraws the overview, and pays a fit
    /// still owed because there was nothing to fit when the surface was first laid out.
    /// </summary>
    public static readonly StyledProperty<CanvasBounds?> ExtentProperty =
        AvaloniaProperty.Register<PanZoomSurface, CanvasBounds?>(nameof(Extent));

    /// <summary>What the overview draws of the content; null draws its outline.</summary>
    public static readonly StyledProperty<IPanZoomOverview?> OverviewProperty =
        AvaloniaProperty.Register<PanZoomSurface, IPanZoomOverview?>(nameof(Overview));

    /// <summary>The edge of the viewport's box on the overview — the theme's text colour unless a host ships its own.</summary>
    public static readonly StyledProperty<IBrush?> MiniMapViewportStrokeProperty =
        AvaloniaProperty.Register<PanZoomSurface, IBrush?>(nameof(MiniMapViewportStroke));

    /// <summary>The inside of the viewport's box on the overview; null is its edge's colour, faint.</summary>
    public static readonly StyledProperty<IBrush?> MiniMapViewportFillProperty =
        AvaloniaProperty.Register<PanZoomSurface, IBrush?>(nameof(MiniMapViewportFill));

    /// <summary>Where the view stands.</summary>
    public static readonly DirectProperty<PanZoomSurface, PanZoomView> ViewProperty =
        AvaloniaProperty.RegisterDirect<PanZoomSurface, PanZoomView>(nameof(View), surface => surface.View);

    /// <summary>
    /// Where the view is drawn: <see cref="View"/> itself, except while a stepped zoom glides there, when it is the view of the frame
    /// on screen — raised for each frame. What a host draws over the content in screen space (a measurement, a handle's size) follows
    /// this, so it stays on the content the whole way; what is reckoned from where the reader is going (the resolution to render at,
    /// a remembered view) follows <see cref="View"/>.
    /// </summary>
    public static readonly DirectProperty<PanZoomSurface, PanZoomView> ShownViewProperty =
        AvaloniaProperty.RegisterDirect<PanZoomSurface, PanZoomView>(nameof(ShownView), surface => surface.ShownView);

    /// <summary>The zoom against the content's own size (<see cref="NaturalScale"/>), as a percentage: what the readout says.</summary>
    public static readonly DirectProperty<PanZoomSurface, double> ZoomPercentProperty =
        AvaloniaProperty.RegisterDirect<PanZoomSurface, double>(nameof(ZoomPercent), surface => surface.ZoomPercent);

    /// <summary>The view was moved by the reader or the host; not raised for a fit the surface made for itself.</summary>
    public static readonly RoutedEvent<PanZoomViewChangedEventArgs> ViewChangedEvent =
        RoutedEvent.Register<PanZoomSurface, PanZoomViewChangedEventArgs>(nameof(ViewChanged), RoutingStrategies.Direct);

    private enum Gesture { None, Pan, Overview }

    private readonly MatrixTransform _transform = new();
    private ContentPresenter? _presenter;
    private PanZoomOverview? _overview;
    private readonly List<(Button Chip, EventHandler<RoutedEventArgs> Act)> _chips = [];

    private PanZoomView _view = new(1, 0, 0);
    private double _zoomPercent = 100;
    private bool _fitPending = true;

    private Gesture _gesture;
    private Point _dragFrom;
    private PanZoomView _dragView;
    private bool _panned;
    private double _pinchWas;

    // The view as drawn, which trails View while a glide is under way, and the glide drawing it there.
    private PanZoomView _drawn = new(1, 0, 0);
    private PanZoomView _glideFrom;
    private TimeSpan? _glideStarted;

    /// <summary>How long the glide under way lasts: <see cref="GlideDuration"/> for a stepped zoom, a host's own for a move it asks for.</summary>
    private TimeSpan _glideLength;

    /// <summary>The glide under way is a host's slow move (<see cref="MoveTo"/>): eased in and out, and a hand on the surface stops it where it is drawn.</summary>
    private bool _moving;
    private bool _gliding;
    private bool _frameAsked;

    static PanZoomSurface() => FocusableProperty.OverrideDefaultValue<PanZoomSurface>(false);

    public PanZoomSurface()
    {
        SizeChanged += (_, _) => Refresh();

        // Ahead of the content: a surface that owns its viewport zooms whatever the wheel is over, as the WPF one's preview did.
        AddHandler(PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel);

        // Two fingers on a touch screen, and a touchpad's pinch where the platform reports one as such.
        GestureRecognizers.Add(new PinchGestureRecognizer());
        AddHandler(PinchEvent, OnPinch);
        AddHandler(PinchEndedEvent, (_, _) => _pinchWas = 0);
        AddHandler(PointerTouchPadGestureMagnifyEvent, OnMagnify);
    }

    public double MinScale
    {
        get => GetValue(MinScaleProperty);
        set => SetValue(MinScaleProperty, value);
    }

    public double MaxScale
    {
        get => GetValue(MaxScaleProperty);
        set => SetValue(MaxScaleProperty, value);
    }

    public double FitUpTo
    {
        get => GetValue(FitUpToProperty);
        set => SetValue(FitUpToProperty, value);
    }

    public double NaturalScale
    {
        get => GetValue(NaturalScaleProperty);
        set => SetValue(NaturalScaleProperty, value);
    }

    public bool ZoomOnPlainWheel
    {
        get => GetValue(ZoomOnPlainWheelProperty);
        set => SetValue(ZoomOnPlainWheelProperty, value);
    }

    public bool ShowZoomChrome
    {
        get => GetValue(ShowZoomChromeProperty);
        set => SetValue(ShowZoomChromeProperty, value);
    }

    public TimeSpan GlideDuration
    {
        get => GetValue(GlideDurationProperty);
        set => SetValue(GlideDurationProperty, value);
    }

    public MiniMapCorner MiniMapCorner
    {
        get => GetValue(MiniMapCornerProperty);
        set => SetValue(MiniMapCornerProperty, value);
    }

    public CanvasBounds? Extent
    {
        get => GetValue(ExtentProperty);
        set => SetValue(ExtentProperty, value);
    }

    public IPanZoomOverview? Overview
    {
        get => GetValue(OverviewProperty);
        set => SetValue(OverviewProperty, value);
    }

    public IBrush? MiniMapViewportStroke
    {
        get => GetValue(MiniMapViewportStrokeProperty);
        set => SetValue(MiniMapViewportStrokeProperty, value);
    }

    public IBrush? MiniMapViewportFill
    {
        get => GetValue(MiniMapViewportFillProperty);
        set => SetValue(MiniMapViewportFillProperty, value);
    }

    public PanZoomView View
    {
        get => _view;
        private set => SetAndRaise(ViewProperty, ref _view, value);
    }

    public PanZoomView ShownView
    {
        get => _drawn;
        private set => SetAndRaise(ShownViewProperty, ref _drawn, value);
    }

    public double ZoomPercent
    {
        get => _zoomPercent;
        private set => SetAndRaise(ZoomPercentProperty, ref _zoomPercent, value);
    }

    public event EventHandler<PanZoomViewChangedEventArgs>? ViewChanged
    {
        add => AddHandler(ViewChangedEvent, value);
        remove => RemoveHandler(ViewChangedEvent, value);
    }

    /// <summary>What the surface reckons against: the host's <see cref="Extent"/>, else the laid-out content at the origin.</summary>
    private CanvasBounds? CurrentExtent =>
        Extent ?? (_presenter is { Bounds: { Width: > 0, Height: > 0 } laid }
                       ? new CanvasBounds(0, 0, laid.Width, laid.Height)
                       : null);

    // ── The view ──────────────────────────────────────────────────────────────

    /// <summary>The content scaled to sit wholly inside the viewport, centred — never larger than <see cref="FitUpTo"/> allows.</summary>
    /// <param name="glide">False lands it at once: a host showing something new, rather than the reader asking for a fit.</param>
    public void FitToContent(bool glide = true) => Fit(automatic: false, glide);

    /// <summary>The content at its own size (<see cref="NaturalScale"/>), centred across and a little below the top.</summary>
    /// <param name="glide">False lands it at once: a host showing something new, rather than the reader asking for 1:1.</param>
    public void ActualSize(bool glide = true)
    {
        if (CurrentExtent is not { } extent) return;
        var scale = NaturalScale;
        Show(new PanZoomView(scale, (Bounds.Width - extent.Width * scale) / 2 - extent.MinX * scale, ActualSizeTop - extent.MinY * scale), glide: glide);
        _fitPending = false;
    }

    /// <summary>Zooms about the middle of the viewport, as the −/+ chips do.</summary>
    public void ZoomBy(double factor) => ZoomAt(factor, new Point(Bounds.Width / 2, Bounds.Height / 2), glide: true);

    /// <summary>Zooms to an exact scale about the middle of the viewport — what a preset picker asks for. The middle stays put,
    /// so picking 150% magnifies what the reader was already looking at rather than sending them somewhere else at 150%.</summary>
    public void ZoomTo(double scale)
    {
        if (scale <= 0 || _view.Scale <= 0) return;
        ZoomBy(scale / _view.Scale);
    }

    /// <summary>
    /// Brings a part of the content into view without touching the zoom — for content that has grown where the reader asked it
    /// to. They asked for that part, not for a different view of everything, so the view moves the least that shows it.
    /// </summary>
    public void Reveal(CanvasBounds part)
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0) return;

        var shown = PanZoomGeometry.Reveal(_view, part, Bounds.Width, Bounds.Height);
        if (shown == _view) return;

        Show(shown);
        _fitPending = false;
    }

    /// <summary>Puts the view where it was — a host's remembered view, rather than a fit.</summary>
    public void RestoreView(PanZoomView view)
    {
        if (view.Scale <= 0) return;
        Show(view);
        _fitPending = false;
    }

    /// <summary>
    /// A slow move a host asks for — a slideshow's drift across a picture: the view glides from where it is drawn to
    /// <paramref name="view"/> over <paramref name="length"/>, eased in and out so it sets off and arrives at rest, and scaled at an
    /// even rate about the one point the two views share, as a camera moves in on it. A hand on the surface stops it where it is.
    /// </summary>
    public void MoveTo(PanZoomView view, TimeSpan length)
    {
        if (view.Scale <= 0) return;
        Show(view, glide: true, length: length);
        _fitPending = false;
    }

    /// <summary>A fit the surface still owes is paid once there is room and something to fit; otherwise the overview is redrawn.</summary>
    private void Refresh()
    {
        if (_fitPending) Fit(automatic: true);
        else SyncOverview();
    }

    /// <summary>
    /// <paramref name="automatic"/> marks a fit the surface decided on itself — on first layout, or once its content arrived —
    /// which is not reported as a view change, and lands at once.
    /// </summary>
    private void Fit(bool automatic, bool glide = false)
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0 || CurrentExtent is not { Width: > 0, Height: > 0 } extent) return;

        var fitted = PanZoomGeometry.Fit(extent, Bounds.Width, Bounds.Height, MinScale, Math.Min(FitUpTo, MaxScale));
        if (fitted.Scale <= 0) return;

        Show(fitted, report: !automatic, glide: glide && !automatic);
        _fitPending = false;   // only after a real fit, so an unmeasured first pass tries again
    }

    private void ZoomAt(double factor, Point anchor, bool glide)
    {
        Show(PanZoomGeometry.ZoomAt(_view, anchor.X, anchor.Y, factor, MinScale, MaxScale), glide: glide);
        _fitPending = false;
    }

    /// <summary>
    /// The view is <paramref name="view"/> from now on; it is drawn there at once, or — <paramref name="glide"/> — over
    /// <see cref="GlideDuration"/>, or a host's own <paramref name="length"/>, from wherever it is drawn now, a glide under way
    /// included, so a run of wheel notches is one unbroken movement.
    /// </summary>
    private void Show(PanZoomView view, bool report = true, bool glide = false, TimeSpan? length = null)
    {
        View = view;
        ZoomPercent = view.Scale / NaturalScale * 100;
        SyncOverview();

        _glideLength = length ?? GlideDuration;
        _moving = length is not null;
        if (glide && _glideLength > TimeSpan.Zero && _drawn != view && TopLevel.GetTopLevel(this) is { } top)
        {
            _glideFrom = _drawn;
            _glideStarted = null;
            _gliding = true;
            AskForGlideFrame(top);
        }
        else
        {
            _gliding = false;
            Draw(view);
        }

        if (report) RaiseEvent(new PanZoomViewChangedEventArgs(ViewChangedEvent, view));
    }

    private void Draw(PanZoomView view)
    {
        ShownView = view;
        _transform.Matrix = new Matrix(view.Scale, 0, 0, view.Scale, view.X, view.Y);
    }

    private void AskForGlideFrame(TopLevel top)
    {
        if (_frameAsked) return;
        _frameAsked = true;
        top.RequestAnimationFrame(OnGlideFrame);
    }

    /// <summary>One frame of the glide: eased out, so it sets off at once and settles gently where it was asked to go — or, a host's
    /// slow move, eased in and out.</summary>
    private void OnGlideFrame(TimeSpan now)
    {
        _frameAsked = false;
        if (!_gliding) return;

        _glideStarted ??= now;
        var progress = Math.Clamp((now - _glideStarted.Value).TotalMilliseconds / Math.Max(1, _glideLength.TotalMilliseconds), 0, 1);
        var eased = _moving ? progress * progress * (3 - 2 * progress) : 1 - Math.Pow(1 - progress, 3);
        Draw(PanZoomGeometry.Glide(_glideFrom, _view, eased));

        if (progress < 1 && TopLevel.GetTopLevel(this) is { } top) AskForGlideFrame(top);
        else LandGlide();
    }

    /// <summary>Any glide under way is over: the view is drawn where it was going.</summary>
    private void LandGlide()
    {
        _gliding = false;
        if (_drawn != _view) Draw(_view);
    }

    // ── Template, properties, lifetime ────────────────────────────────────────

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        if (_presenter is not null) _presenter.SizeChanged -= ContentResized;
        if (_overview is not null)
        {
            _overview.PointerPressed -= OverviewPressed;
            _overview.PointerMoved -= OverviewMoved;
            _overview.PointerReleased -= OverviewReleased;
            _overview.PointerCaptureLost -= OverviewCaptureLost;
        }
        foreach (var (chip, act) in _chips) chip.Click -= act;
        _chips.Clear();

        base.OnApplyTemplate(e);

        _presenter = e.NameScope.Find<ContentPresenter>(ContentPresenterPart);
        _overview  = e.NameScope.Find<PanZoomOverview>(OverviewPart);

        if (_presenter is not null)
        {
            _presenter.RenderTransform = _transform;
            _presenter.SizeChanged += ContentResized;
        }
        if (_overview is not null)
        {
            _overview.PointerPressed += OverviewPressed;
            _overview.PointerMoved += OverviewMoved;
            _overview.PointerReleased += OverviewReleased;
            _overview.PointerCaptureLost += OverviewCaptureLost;
        }

        Chip(ZoomOutPart, () => ZoomBy(1 / ChipStep));
        Chip(ZoomInPart, () => ZoomBy(ChipStep));
        Chip(FitPart, () => FitToContent());
        Chip(ActualSizePart, () => ActualSize());

        ShowCorner();
        SyncOverview();

        void Chip(string part, Action act)
        {
            if (e.NameScope.Find<Button>(part) is not { } chip) return;
            EventHandler<RoutedEventArgs> clicked = (_, args) => { args.Handled = true; act(); };
            chip.Click += clicked;
            _chips.Add((chip, clicked));
        }
    }

    /// <summary>A pane to UI Automation, so the id its host gives it finds it — the WPF surface was one too, and a journey aims a drop at it.</summary>
    protected override AutomationPeer OnCreateAutomationPeer() => new PanZoomSurfaceAutomationPeer(this);

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        LandGlide();   // off screen, no frame will come to finish it
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ExtentProperty) Refresh();
        else if (change.Property == NaturalScaleProperty) ZoomPercent = _view.Scale / NaturalScale * 100;
        else if (change.Property == MiniMapCornerProperty) ShowCorner();
        else if (change.Property == OverviewProperty)
        {
            if (change.OldValue is IPanZoomOverview was) was.Changed -= OverviewContentChanged;
            if (change.NewValue is IPanZoomOverview now) now.Changed += OverviewContentChanged;
            SyncOverview();
        }
    }

    /// <summary>The content laid itself out again at another size: the extent moved with it.</summary>
    private void ContentResized(object? sender, SizeChangedEventArgs e)
    {
        if (Extent is null) Refresh();
    }

    // ── Wheel and pinch ───────────────────────────────────────────────────────

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if (e.Delta.Y == 0) return;
        if (!ZoomOnPlainWheel && (e.KeyModifiers & KeyModifiers.Control) == 0) return;

        ZoomAt(e.Delta.Y > 0 ? WheelStep : 1 / WheelStep, e.GetPosition(this), glide: true);
        e.Handled = true;
    }

    /// <summary>A pinch reports its scale since it began; the zoom follows it step by step, about the fingers' midpoint.</summary>
    private void OnPinch(object? sender, PinchEventArgs e)
    {
        if (e.Scale <= 0) return;
        var factor = _pinchWas > 0 ? e.Scale / _pinchWas : e.Scale;
        _pinchWas = e.Scale;

        ZoomAt(factor, e.ScaleOrigin, glide: false);
        e.Handled = true;
    }

    private void OnMagnify(object? sender, PointerDeltaEventArgs e)
    {
        if (e.Delta.X <= -1) return;
        ZoomAt(1 + e.Delta.X, e.GetPosition(this), glide: false);
        e.Handled = true;
    }

    // ── Pan ───────────────────────────────────────────────────────────────────

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.Handled) return;   // something on the content already claimed this press

        // A hand on the surface takes it where it is going: a drag starts from the view, not from a glide on its way there.
        if (_moving && _gliding) View = _drawn;   // a slow move stops where it is, rather than jumping to where it was going
        LandGlide();

        var point  = e.GetCurrentPoint(this);
        var middle = point.Properties.IsMiddleButtonPressed;
        if (!middle && !point.Properties.IsLeftButtonPressed) return;

        _gesture  = Gesture.Pan;
        _dragFrom = point.Position;
        _dragView = _view;
        _panned   = middle;
        if (middle) e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_gesture != Gesture.Pan) return;

        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed && !point.Properties.IsMiddleButtonPressed) { EndPan(e.Pointer); return; }

        var moved = point.Position - _dragFrom;
        if (!_panned)
        {
            if (Math.Abs(moved.X) + Math.Abs(moved.Y) <= PanDeadZone) return;
            _panned = true;
            e.Pointer.Capture(this);   // a pan now, not a click: the drag stays the surface's wherever the pointer goes
        }

        Show(_dragView with { X = _dragView.X + moved.X, Y = _dragView.Y + moved.Y });
        _fitPending = false;
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_gesture != Gesture.Pan) return;

        var panned = _panned;
        EndPan(e.Pointer);
        if (panned) e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_gesture == Gesture.Pan) _gesture = Gesture.None;
    }

    private void EndPan(IPointer pointer)
    {
        _gesture = Gesture.None;
        _panned  = false;
        if (ReferenceEquals(pointer.Captured, this)) pointer.Capture(null);
    }

    // ── Overview ──────────────────────────────────────────────────────────────

    private void SyncOverview()
    {
        var extent  = CurrentExtent;
        var mapping = extent is { } bounds && _overview is { Width: > 0, Height: > 0 } part
            ? PanZoomGeometry.MiniMap(bounds, _view, Bounds.Width, Bounds.Height, part.Width, part.Height)
            : null;

        PseudoClasses.Set(OverviewShown, mapping is not null);
        _overview?.Show(mapping, extent, Overview);
    }

    private void OverviewContentChanged(object? sender, EventArgs e) => _overview?.Redraw();

    private void OverviewPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_overview is null || !e.GetCurrentPoint(_overview).Properties.IsLeftButtonPressed) return;

        _gesture = Gesture.Overview;
        e.Pointer.Capture(_overview);
        CentreOnOverview(e.GetPosition(_overview));
        e.Handled = true;
    }

    private void OverviewMoved(object? sender, PointerEventArgs e)
    {
        if (_gesture != Gesture.Overview || _overview is null) return;
        CentreOnOverview(e.GetPosition(_overview));
        e.Handled = true;
    }

    private void OverviewReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_gesture != Gesture.Overview) return;
        _gesture = Gesture.None;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private void OverviewCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (_gesture == Gesture.Overview) _gesture = Gesture.None;
    }

    /// <summary>The view centred on the content drawn at <paramref name="at"/> on the overview, through the mapping it was drawn with.</summary>
    private void CentreOnOverview(Point at)
    {
        if (_overview?.Mapping is not { } mapping) return;
        Show(PanZoomGeometry.CentreAt(mapping, at.X, at.Y, _view.Scale, Bounds.Width, Bounds.Height));
        _fitPending = false;
    }

    private void ShowCorner()
    {
        var corner = MiniMapCorner;
        PseudoClasses.Set(CornerBottomLeft, corner == MiniMapCorner.BottomLeft);
        PseudoClasses.Set(CornerTopRight, corner == MiniMapCorner.TopRight);
        PseudoClasses.Set(CornerTopLeft, corner == MiniMapCorner.TopLeft);
    }
}

/// <summary>
/// A <see cref="PanZoomSurface"/> as UI Automation sees it: a pane, named by its host's AutomationId, holding what it shows. Without one
/// a surface would be a bare control, which Avalonia leaves out of the automation tree, and its id with it.
/// </summary>
public sealed class PanZoomSurfaceAutomationPeer(PanZoomSurface owner) : ControlAutomationPeer(owner)
{
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Pane;

    protected override bool IsControlElementCore() => true;

    protected override bool IsContentElementCore() => true;
}
