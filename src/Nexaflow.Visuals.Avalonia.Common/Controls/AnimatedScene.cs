using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;

namespace Nexaflow.Visuals.Avalonia.Common.Controls;

/// <summary>
/// Base for a theme's animated backdrop — the control a <c>Scene.{Region}</c> template realises behind
/// a <see cref="ThemedRegion"/>. It owns everything every scene needs and nothing about any particular
/// art: the build/rebuild cycle, the frames (so a rebuild drops the previous set of animations and a minimise
/// pauses them), the staggering and the caching. A scene supplies only <see cref="SceneLayer"/> and
/// <see cref="BuildScene"/>, and drives what moves with <see cref="Loop"/>, <see cref="Follow"/> and <see cref="Animate"/>.
/// <para>
/// A scene is the only forever-animating part of the shell, so its per-frame cost is the shell's idle
/// cost. Three things here exist for that reason and should not be undone casually: every element is
/// cached as a texture after a build; every animation of a scene is advanced from the one frame the scene asks the
/// window for, not a timer each; and every stagger is a time <em>into</em> a running cycle rather than a delayed start.
/// </para>
/// </summary>
public abstract class AnimatedScene : UserControl
{
    /// <summary>
    /// Frame-rate cap for the <em>ambient</em> layers — the big, (near-)stationary translucent fills
    /// (glows, rays, caustics, sway). Halving their update rate is imperceptible since the eye doesn't
    /// track them. Travelling sprites are deliberately NOT capped: any sub-refresh rate reads as judder
    /// on motion the eye follows.
    /// </summary>
    protected const int AmbientFrameRate = 30;

    // Every animation runs as a track the scene holds, so a rebuild can drop the previous set — their bindings removed, the
    // elements back to what they were authored with — and the whole scene can stop asking for frames when the window is
    // minimised.
    private readonly List<Track> _tracks = [];
    private readonly DispatcherTimer _resizeDebounce;
    private WindowMinimizeWatcher? _minimiseWatcher;
    private bool _minimised;
    private bool _built;
    private bool _frameAsked;
    private Size _builtSize;

    // The time the scene has actually run: it runs while the scene is built and visible, stops while the window is
    // minimised, and survives a rebuild. See SceneTime.
    private readonly Stopwatch _runTime = new();

    protected AnimatedScene()
    {
        _resizeDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _resizeDebounce.Tick += (_, _) => { _resizeDebounce.Stop(); Build(); };
        SizeChanged += OnSizeChanged;
        Loaded      += OnLoaded;
        Unloaded    += OnUnloaded;
    }

    /// <summary>The panel the scene's elements are added to — the derived scene's <c>Layer</c>.</summary>
    protected abstract Panel SceneLayer { get; }

    /// <summary>
    /// Populate <see cref="SceneLayer"/> for a region of this size. Called on first layout and again
    /// only when the region actually changes size. Everything is procedural so it re-fits the region.
    /// </summary>
    protected abstract void BuildScene(double width, double height);

    /// <summary>
    /// How long this scene has been running: across rebuilds, and not counting time minimised — which is
    /// exactly the time its animations have advanced. A scene whose art follows a cycle longer than a resize is
    /// likely to wait for enters each rebuild here, so the cycle carries on where it was rather than starting
    /// over. For a rare event that is the difference between rare and "every time the window is resized".
    /// Starts again from zero when the scene is unloaded, along with everything else.
    /// </summary>
    protected TimeSpan SceneTime => _runTime.Elapsed;

    // Pause the scene only when the window is genuinely hidden (minimised) — NOT merely unfocused, so a
    // window parked on a second monitor keeps animating while the user works elsewhere.
    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        _minimiseWatcher?.Dispose();   // idempotent across Loaded/Unloaded cycles
        _minimiseWatcher = WindowMinimizeWatcher.Attach(this, minimised => { _minimised = minimised; ApplyPauseState(); });
        _minimised = TopLevel.GetTopLevel(this) is Window { WindowState: WindowState.Minimized };
        ApplyPauseState();
    }

    private void OnUnloaded(object? sender, RoutedEventArgs e)
    {
        _resizeDebounce.Stop();
        _minimiseWatcher?.Dispose();
        _minimiseWatcher = null;
        StopTracks();
        _runTime.Reset();
        _built = false;
        SceneLayer.Children.Clear();
    }

    private void ApplyPauseState()
    {
        if (_minimised) _runTime.Stop();
        else if (_built)
        {
            _runTime.Start();
            AskForFrame();
        }
    }

    // Unbinding every track at once leaves nothing driving the cleared elements, rather than waiting for them to be collected.
    private void StopTracks()
    {
        foreach (var track in _tracks) track.Dispose();
        _tracks.Clear();
    }

    // First layout builds immediately; later resizes rebuild once the size settles.
    private void OnSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (!_built) { Build(); return; }
        _resizeDebounce.Stop();
        _resizeDebounce.Start();
    }

    private void Build()
    {
        var size = Bounds.Size;
        if (size.Width < 2 || size.Height < 2) return;

        // A scene is a function of its size, and layout settles over more than one pass — the passes after the first arrive
        // at the size already built. Rebuilding for those would tear down and restart every animation a moment after the
        // scene appeared, which reads as the whole backdrop stuttering once on startup. Only a real size change is worth one.
        if (_built && Math.Abs(size.Width  - _builtSize.Width)  < 0.5
                   && Math.Abs(size.Height - _builtSize.Height) < 0.5) return;

        _built     = true;
        _builtSize = size;

        StopTracks();
        SceneLayer.Children.Clear();
        BuildScene(size.Width, size.Height);

        // Everything a scene draws is immutable vector art whose only per-frame change is its opacity or its transform.
        // Uncached, every gradient fill and stroke is drawn again on every frame; cached, a frame is a texture composite. A
        // scene that needs a sprite rendered at other than 1x calls Cache() itself while it still knows the scale; this only
        // fills in what it didn't.
        foreach (var child in SceneLayer.Children)
            child.CacheMode ??= new BitmapCache();

        ApplyPauseState();   // a rebuild starts the scene running; honour minimise if it is hidden
    }

    /// <summary>
    /// Cache <paramref name="element"/> as a texture rendered at <paramref name="renderAtScale"/>.
    /// Pass the scale the element is drawn at: a sprite scaled up by a <see cref="ScaleTransform"/> and
    /// cached at 1x is resampled upwards, and softens.
    /// </summary>
    protected static void Cache(Visual element, double renderAtScale)
        => element.CacheMode = new BitmapCache { RenderAtScale = Math.Max(1.0, renderAtScale) };

    /// <summary>A forever, auto-reversing eased oscillation, <paramref name="seconds"/> each way, entered at <paramref name="phaseSeconds"/>.</summary>
    protected void Loop(AvaloniaObject target, StyledProperty<double> property,
                        double from, double to, double seconds, double phaseSeconds, int? fps = null)
        => Animate(target, property, CurveAnimation.Oscillation(from, to, TimeSpan.FromSeconds(seconds)), fps, phaseSeconds);

    /// <summary>
    /// Drive <paramref name="property"/> by <paramref name="animation"/> from this build on (held by the scene, so a rebuild
    /// drops it and a minimise pauses it). An optional <paramref name="fps"/> caps the update rate — passed only for ambient
    /// layers. <paramref name="phaseSeconds"/> spreads elements around the cycle.
    /// </summary>
    protected void Animate(AvaloniaObject target, StyledProperty<double> property, CurveAnimation animation,
                           int? fps = null, double phaseSeconds = 0)
    {
        // Stagger by entering a running cycle part-way, never by delaying the start: a delayed animation leaves its element
        // still at whatever it was authored with — for up to the whole stagger — and then snaps it to the animation's first
        // value when it begins, which reads as a hitch.
        var track = new Track(animation, SceneTime - TimeSpan.FromSeconds(phaseSeconds),
                              fps is int rate && rate > 0 ? TimeSpan.FromSeconds(1.0 / rate) : TimeSpan.Zero);
        track.Binding = target.Bind(property, track, BindingPriority.Animation);
        track.Advance(SceneTime);
        _tracks.Add(track);
        AskForFrame();
    }

    /// <summary>
    /// Drive <paramref name="property"/> by <paramref name="curve"/> — seconds into a cycle of
    /// <paramref name="cycleSeconds"/>, to a value — entered at <paramref name="phaseSeconds"/>. For motion
    /// that answers to a model the whole scene shares rather than to its own loop: every element that follows
    /// the model is entered at the same phase, so they stay in step for as long as the scene runs.
    /// </summary>
    protected void Follow(AvaloniaObject target, StyledProperty<double> property, Func<double, double> curve,
                          double cycleSeconds, double phaseSeconds, int? fps = null)
        => Animate(target, property, new CurveAnimation(curve, TimeSpan.FromSeconds(cycleSeconds)),
                   fps, phaseSeconds % cycleSeconds);

    /// <summary>
    /// A set-once brush as an immutable one, so the renderer can share it without tracking changes. Everything a scene
    /// builds is immutable after creation (only element opacity and transforms animate).
    /// </summary>
    protected static IImmutableBrush Frozen(IBrush brush) => brush.ToImmutable();

    private void AskForFrame()
    {
        if (_frameAsked || !_built || _minimised || _tracks.Count == 0) return;
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        _frameAsked = true;
        top.RequestAnimationFrame(OnFrame);
    }

    private void OnFrame(TimeSpan _)
    {
        _frameAsked = false;
        if (!_built || _minimised) return;

        var now = SceneTime;
        foreach (var track in _tracks) track.Advance(now);
        AskForFrame();
    }

    /// <summary>One animated property: its animation, when its cycle began on the scene's clock, and how often it may move.</summary>
    private sealed class Track(CurveAnimation animation, TimeSpan began, TimeSpan every) : IObservable<double>, IDisposable
    {
        private IObserver<double>? _observer;
        private TimeSpan? _moved;

        public IDisposable? Binding { get; set; }

        public IDisposable Subscribe(IObserver<double> observer)
        {
            _observer = observer;
            return this;
        }

        public void Advance(TimeSpan now)
        {
            if (_observer is null) return;
            if (_moved is { } last && now - last < every) return;
            _moved = now;
            _observer.OnNext(animation.ValueAt(now - began));
        }

        public void Dispose()
        {
            _observer = null;
            var binding = Binding;
            Binding = null;
            binding?.Dispose();
        }
    }
}
