using System.IO;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Platform;
using Avalonia.Rendering;
using Avalonia.Rendering.Composition;
using Nexaflow.Features.Model3D.Models;
using Nexaflow.Features.Model3D.Rendering;
using Nexaflow.Features.Model3D.Viewing;
using Avalonia.Automation.Peers;
using Nexaflow.Localization;

namespace Nexaflow.Features.Model3D.Controls;

/// <summary>
/// The stage: a <see cref="ModelScene"/> drawn with OpenGL through the eyes of a <see cref="StageCamera"/>, and the mouse and keys that
/// move that camera. Drag with the left or right button to turn the model on its turntable. Shift-drag or middle-drag slides it, and
/// Ctrl-drag zooms. Alt + right-drag spins it about the green axis. The wheel zooms toward the pointer. The arrows turn it, Shift with an
/// arrow slides it, + and − zoom, and Home glides back to the opening view. It draws a frame whenever the camera moves or what it shows
/// changes, and only then. It can also hand over the frame it draws as a PNG, which is what the assistant sees.
/// </summary>
/// <remarks>
/// Drawing goes through Avalonia's <see cref="OpenGlControlBase"/>, on the compositor's GPU (ANGLE over Direct3D on Windows). Where the
/// compositor has no GPU to share, <see cref="CannotDraw"/> turns true and the view says so in place of the model.
/// </remarks>
public sealed class StageViewport : OpenGlControlBase, ICustomHitTest
{
    /// <summary>Degrees the model turns per pixel dragged.</summary>
    private const double DegreesPerPixel = 0.4;

    /// <summary>Degrees one press of an arrow turns it, and the share of the view one Shift + arrow slides it.</summary>
    private const double KeyTurn = 10, KeySlide = 0.05;

    /// <summary>The zoom one wheel notch or one + / − press makes.</summary>
    private const double ZoomStep = 1.15;

    /// <summary>How long a capture waits for a frame before saying there is none, e.g. while the page is not on screen.</summary>
    private static readonly TimeSpan CaptureWait = TimeSpan.FromSeconds(3);

    public static readonly StyledProperty<ModelScene?> SceneProperty =
        AvaloniaProperty.Register<StageViewport, ModelScene?>(nameof(Scene));

    public static readonly StyledProperty<StageCamera?> CameraProperty =
        AvaloniaProperty.Register<StageViewport, StageCamera?>(nameof(Camera));

    public static readonly StyledProperty<bool> ShowWireframeProperty =
        AvaloniaProperty.Register<StageViewport, bool>(nameof(ShowWireframe));

    public static readonly StyledProperty<IBrush?> StageBackgroundProperty =
        AvaloniaProperty.Register<StageViewport, IBrush?>(nameof(StageBackground));

    public static readonly StyledProperty<IBrush?> WireframeBrushProperty =
        AvaloniaProperty.Register<StageViewport, IBrush?>(nameof(WireframeBrush));

    public static readonly DirectProperty<StageViewport, bool> CannotDrawProperty =
        AvaloniaProperty.RegisterDirect<StageViewport, bool>(nameof(CannotDraw), s => s.CannotDraw);

    private readonly List<TaskCompletionSource<byte[]?>> _captures = [];
    private StageRenderer? _renderer;
    private Dictionary<SceneTexture, DecodedPicture>? _pictures;
    private bool _cannotDraw;

    // The drag under way: which gesture it is and where the pointer last was.
    private Gesture _gesture;
    private Point _last;
    private Cursor? _turning, _sliding;

    static StageViewport()
    {
        FocusableProperty.OverrideDefaultValue<StageViewport>(true);
    }

    public ModelScene? Scene { get => GetValue(SceneProperty); set => SetValue(SceneProperty, value); }

    public StageCamera? Camera { get => GetValue(CameraProperty); set => SetValue(CameraProperty, value); }

    public bool ShowWireframe { get => GetValue(ShowWireframeProperty); set => SetValue(ShowWireframeProperty, value); }

    /// <summary>What the stage is cleared to, behind the model, and behind it in a capture.</summary>
    public IBrush? StageBackground { get => GetValue(StageBackgroundProperty); set => SetValue(StageBackgroundProperty, value); }

    /// <summary>What the wireframe's edges are drawn in.</summary>
    public IBrush? WireframeBrush { get => GetValue(WireframeBrushProperty); set => SetValue(WireframeBrushProperty, value); }

    /// <summary>True when this display offers no GPU drawing the stage can use, so it shows nothing.</summary>
    public bool CannotDraw
    {
        get => _cannotDraw;
        private set => SetAndRaise(CannotDrawProperty, ref _cannotDraw, value);
    }

    /// <summary>
    /// Draws the next frame and hands it over as a PNG, the size the stage is on screen. It is null when nothing can be drawn: no GPU,
    /// or the page is not on screen long enough for a frame to be drawn.
    /// </summary>
    public async Task<byte[]?> CaptureAsync(CancellationToken ct)
    {
        if (CannotDraw || Bounds.Width < 1 || Bounds.Height < 1) return null;

        var pending = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _captures.Add(pending);
        RequestNextFrameRendering();

        try
        {
            var first = await Task.WhenAny(pending.Task, Task.Delay(CaptureWait, ct));
            return first == pending.Task ? await pending.Task : null;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        finally
        {
            _captures.Remove(pending);
        }
    }

    // ── What it shows ──────────────────────────────────────────────────────────────────────────────

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == CameraProperty)
        {
            if (change.OldValue is StageCamera old) old.Moved -= OnCameraMoved;
            if (change.NewValue is StageCamera camera)
            {
                camera.Moved += OnCameraMoved;
                TellAspect();
            }
            RequestNextFrameRendering();
        }
        else if (change.Property == SceneProperty)
        {
            _pictures = null;
            DecodePictures(change.NewValue as ModelScene);
            RequestNextFrameRendering();
        }
        else if (change.Property == ShowWireframeProperty || change.Property == StageBackgroundProperty || change.Property == WireframeBrushProperty)
        {
            RequestNextFrameRendering();
        }
        else if (change.Property == BoundsProperty)
        {
            TellAspect();
        }
    }

    private void OnCameraMoved(object? sender, EventArgs e) => RequestNextFrameRendering();

    private void TellAspect()
    {
        if (Camera is { } camera && Bounds.Width >= 1 && Bounds.Height >= 1) camera.Aspect = Bounds.Width / Bounds.Height;
    }

    /// <summary>Decodes the scene's pictures off the UI thread; the frames after they arrive draw them.</summary>
    private async void DecodePictures(ModelScene? scene)
    {
        var textures = scene?.Meshes.Select(m => m.Texture).OfType<SceneTexture>().Distinct().ToList();
        if (textures is not { Count: > 0 }) return;

        var decoded = await Task.Run(() => textures
            .Select(t => (Texture: t, Picture: TexturePictures.Decode(t)))
            .Where(d => d.Picture is not null)
            .ToDictionary(d => d.Texture, d => d.Picture!));

        if (!ReferenceEquals(scene, Scene)) return;   // the scene changed while they were decoded
        _pictures = decoded;
        RequestNextFrameRendering();
    }

    // ── Drawing ───────────────────────────────────────────────────────────────────────────────────

    protected override async void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        TellAspect();

        // The same question OpenGlControlBase asks before it draws: a compositor with no GPU to share never calls it back.
        if (ElementComposition.GetElementVisual(this)?.Compositor is { } compositor)
            CannotDraw = await compositor.TryGetCompositionGpuInterop() is null;
    }

    protected override void OnOpenGlInit(GlInterface gl)
    {
        base.OnOpenGlInit(gl);
        try
        {
            _renderer = new StageRenderer(gl, GlVersion);
            CannotDraw = false;
        }
        catch (NotSupportedException)
        {
            _renderer = null;
            CannotDraw = true;
        }
    }

    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        _renderer?.Release();
        _renderer = null;
        base.OnOpenGlDeinit(gl);
    }

    protected override void OnOpenGlLost()
    {
        _renderer = null;
        base.OnOpenGlLost();
    }

    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        if (_renderer is not { } renderer) return;

        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var width = Math.Max(1, (int)(Bounds.Width * scaling));
        var height = Math.Max(1, (int)(Bounds.Height * scaling));

        var camera = Camera;
        if (camera is { IsGliding: true } && camera.Advance()) RequestNextFrameRendering();

        renderer.Show(camera is { HasHome: true } ? Scene : null);
        if (_pictures is { } pictures)
            foreach (var (texture, picture) in pictures) renderer.Paint(texture, picture);

        var frame = new StageFrame(
            camera?.Pose ?? default, camera?.Bounds ?? SceneBounds.Empty, ShowWireframe,
            Rgb(StageBackground), Rgb(WireframeBrush));
        renderer.Draw(fb, width, height, frame);

        if (_captures.Count > 0) Deliver(renderer.Read(fb, width, height), width, height);
    }

    /// <summary>Hands the frame just drawn to every capture waiting on one, as a PNG.</summary>
    private void Deliver(byte[] rgba, int width, int height)
    {
        byte[]? png = null;
        try
        {
            using var bitmap = new WriteableBitmap(new PixelSize(width, height), new Avalonia.Vector(96, 96), PixelFormats.Rgba8888, AlphaFormat.Opaque);
            using (var held = bitmap.Lock())
                for (var y = 0; y < height; y++)
                    System.Runtime.InteropServices.Marshal.Copy(rgba, y * width * 4, held.Address + (y * held.RowBytes), width * 4);

            using var stream = new MemoryStream();
            bitmap.Save(stream);
            png = stream.ToArray();
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or IOException)
        {
            // No picture to hand over: each waiting capture says so.
        }

        foreach (var pending in _captures.ToList()) pending.TrySetResult(png);
        _captures.Clear();
    }

    private static Vector3 Rgb(IBrush? brush) => brush is ISolidColorBrush { Color: var c }
        ? new Vector3(c.R / 255f, c.G / 255f, c.B / 255f)
        : Vector3.Zero;

    // ── The mouse ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>The whole stage takes the pointer, not only where the model is drawn.</summary>
    public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Camera is not { HasHome: true }) return;

        var point = e.GetCurrentPoint(this);
        var gesture = GestureFor(point.Properties, e.KeyModifiers);
        if (gesture == Gesture.None) return;

        _gesture = gesture;
        _last = point.Position;
        e.Pointer.Capture(this);
        Cursor = gesture == Gesture.Slide
            ? _sliding ??= new Cursor(StandardCursorType.SizeAll)
            : _turning ??= new Cursor(StandardCursorType.Hand);
        Focus();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_gesture == Gesture.None || Camera is not { } camera) return;

        var at = e.GetPosition(this);
        var (dx, dy) = (at.X - _last.X, at.Y - _last.Y);
        _last = at;

        switch (_gesture)
        {
            case Gesture.Turntable: camera.Turntable(-dx * DegreesPerPixel, -dy * DegreesPerPixel); break;
            case Gesture.Spin:      camera.Turn(dx * DegreesPerPixel); break;
            case Gesture.Slide:     camera.Drag(dx / Bounds.Height, dy / Bounds.Height); break;
            case Gesture.Zoom:      camera.Zoom(Math.Exp(-dy * 0.01)); break;
        }
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_gesture == Gesture.None) return;
        EndGesture();
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        EndGesture();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (Camera is not { HasHome: true } camera || Bounds.Width < 1 || Bounds.Height < 1) return;

        var at = e.GetPosition(this);
        var fromMiddleX = (at.X - (Bounds.Width / 2)) / (Bounds.Width / 2);
        var fromMiddleY = ((Bounds.Height / 2) - at.Y) / (Bounds.Height / 2);
        camera.ZoomToward(Math.Pow(ZoomStep, e.Delta.Y), fromMiddleX, fromMiddleY);
        e.Handled = true;
    }

    private void EndGesture()
    {
        _gesture = Gesture.None;
        Cursor = null;
    }

    private static Gesture GestureFor(PointerPointProperties buttons, KeyModifiers modifiers)
    {
        if (buttons.IsMiddleButtonPressed) return Gesture.Slide;
        if (!buttons.IsLeftButtonPressed && !buttons.IsRightButtonPressed) return Gesture.None;

        if (modifiers.HasFlag(KeyModifiers.Alt)) return buttons.IsRightButtonPressed ? Gesture.Spin : Gesture.None;
        if (modifiers.HasFlag(KeyModifiers.Shift)) return Gesture.Slide;
        if (modifiers.HasFlag(KeyModifiers.Control)) return Gesture.Zoom;
        return Gesture.Turntable;
    }

    // ── The keys, while the stage has focus ───────────────────────────────────────────────────────

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || Camera is not { HasHome: true } camera) return;

        var slide = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        switch (e.Key)
        {
            case Key.Left when slide:  camera.Pan(KeySlide, 0); break;
            case Key.Right when slide: camera.Pan(-KeySlide, 0); break;
            case Key.Up when slide:    camera.Pan(0, -KeySlide); break;
            case Key.Down when slide:  camera.Pan(0, KeySlide); break;
            case Key.Left:             camera.Turntable(KeyTurn, 0); break;
            case Key.Right:            camera.Turntable(-KeyTurn, 0); break;
            case Key.Up:               camera.Turntable(0, KeyTurn); break;
            case Key.Down:             camera.Turntable(0, -KeyTurn); break;
            case Key.Add or Key.OemPlus:       camera.Zoom(ZoomStep); break;
            case Key.Subtract or Key.OemMinus: camera.Zoom(1 / ZoomStep); break;
            case Key.Home:             camera.GlideHome(); break;
            default: return;
        }
        e.Handled = true;
    }

    /// <summary>The stage to UI Automation: a pane named for what it shows, which takes the pointer and the keys.</summary>
    protected override AutomationPeer OnCreateAutomationPeer() => new StagePeer(this);

    private sealed class StagePeer(StageViewport owner) : ControlAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Pane;

        protected override string GetNameCore() => Str.Get("Model3D.Stage.Name");

        protected override string? GetHelpTextCore() => Str.Get("Model3D.Toolbar.TurnHint");

        protected override bool IsControlElementCore() => true;

        protected override bool IsContentElementCore() => true;
    }

    private enum Gesture { None, Turntable, Spin, Slide, Zoom }
}
