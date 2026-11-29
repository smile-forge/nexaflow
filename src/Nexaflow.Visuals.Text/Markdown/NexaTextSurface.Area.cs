using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Binding;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Visuals.Text.Editing;
using Nexaflow.Visuals.Text.Painting;
using Nexaflow.Visuals.Text.Markdown;
using Nexaflow.Markdown.Prose;
using Nexaflow.Markdown.Engine.Prose;

namespace Nexaflow.Visuals.Text.Markdown;

public sealed partial class NexaTextSurface
{
    /// <summary>
    /// Shows content being written and passes on what the reader does to it: paints what the engine laid — with the caret, what
    /// is picked out and the wave under what could not be read — and hands every key to the engine, which holds the content, its
    /// reading, its layout and the state of writing it (<see cref="ContentEngine"/>).
    /// <para>
    /// The pointer gesture is split into <see cref="BeginPointerSelect"/> / <see cref="ExtendPointerSelect"/> /
    /// <see cref="EndPointerSelect"/>, which this element's own mouse handlers call, so a gesture can also be driven by position
    /// alone — through the surface, which is how tests press, drag and release with no mouse.
    /// </para>
    /// <para>
    /// The surface's and nothing else's: made once over the surface's engine, and drawn again in whatever the surface is drawn in
    /// (<see cref="Restyle"/>), so nothing outside the surface ever holds it.
    /// </para>
    /// </summary>
    private sealed class ShownArea : FrameworkElement
    {
        private static readonly TimeSpan BlinkRate = TimeSpan.FromMilliseconds(600);

        private Brush _wash;

        private DispatcherTimer? _blink;
        private bool _caretVisible = true;

        /// <summary>Set while the element is being measured, when laying out again needs no second measure.</summary>
        private bool _measuring;
        private Point _pressedAt;
        /// <summary>Whether a press is held, so a move far enough from it is a drag.</summary>
        private bool _pressing;

        /// <summary>Whether the pointer is on the corner's buttons, which are faint until it is.</summary>
        private bool _onCorner;

        /// <summary>How faint the corner is until the pointer is on it.</summary>
        private const double Faint = 0.55;
        /// <summary>Draws for <paramref name="owner"/>, whose engine holds the content, its layout and the state of writing it.</summary>
        /// <param name="palette">The theme it is drawn in, until the surface says another (<see cref="Restyle"/>).</param>
        public ShownArea(NexaTextSurface owner, LayoutStyle palette)
        {
            _owner = owner;
            _engine = owner._engine;
            Palette = palette;
            _wash = Wash(palette);

            _engine.Changed += OnChanged;
            _engine.PreRender += OnLaid;
            _engine.CaretTaken += OnCaretTaken;
            _engine.Remarked += OnRemarked;
            _engine.Revealing += OnRevealing;
            _engine.Rebound += OnRebound;
            _engine.Reread += OnReread;
            _engine.Grew += OnGrew;
            _engine.ViewMoved += OnViewMoved;
            _engine.Bringing += OnBringing;
            RenderTransform = _slid;

            SnapsToDevicePixels = true;
            Cursor = Cursors.IBeam;

            // Never take keyboard focus: the surface holding this element takes it and hands every key to the engine
            // (NexaTextSurface.Keys), so focus stays on one control whichever piece of the content was pressed.
            Focusable = false;

            Loaded += (_, _) => HookSideways();
            Unloaded += (_, _) =>
            {
                StopBlinking();
                Tip(null);
                UnhookSideways();
            };
        }

        /// <summary>
        /// Drawn in <paramref name="palette"/> from now on — the theme changed, the size text is set at, the screen's pixels — over the same
        /// engine, so what it shows is kept.
        /// </summary>
        public void Restyle(LayoutStyle palette)
        {
            Palette = palette;
            _wash = Wash(palette);
            _errorPen = _warningPen = _caretPen = null;

            InvalidateMeasure();
            InvalidateVisual();
        }

        private void OnChanged(object? sender, bool held)
        {
            // Never blinked out mid-keystroke.
            if (held) HoldCaretVisible();
            InvalidateVisual();
        }

        private void OnLaid(object? sender, EventArgs args)
        {
            if (!_measuring) InvalidateMeasure();

            // Laid out again, so the links a screen reader was told of are not the ones there now.
            UIElementAutomationPeer.FromElement(_owner)?.ResetChildrenCache();
        }

        /// <summary>Bound content changed on whatever thread it walked on; it is laid out again here, on this element's.</summary>
        private void OnRebound(object? sender, IBoundContent changed) =>
            Dispatcher.BeginInvoke(() => _engine.Rebind(changed));

        /// <summary>A slower reading of what is shown landed on whatever thread read it; the content is laid out again here, on this element's.</summary>
        private void OnReread(object? sender, EventArgs args) => Dispatcher.BeginInvoke(Relanded);

        /// <summary>Lays again what a slower reading that landed was asked for by, and nothing else.</summary>
        private void Relanded()
        {
            _engine.RelayLanded();
            InvalidateMeasure();
            InvalidateVisual();
        }

        /// <summary>
        /// A long document has more to lay — the reader came near what was not laid yet, or more of it has been read — on whatever
        /// thread said so. It is laid here, on this element's, keeping everything already laid.
        /// </summary>
        private void OnGrew(object? sender, EventArgs args) => Dispatcher.BeginInvoke(Grown);

        private void Grown()
        {
            _engine.Relay();
            InvalidateMeasure();
            InvalidateVisual();
        }

        private void OnCaretTaken(object? sender, EventArgs args)
        {
            // Whether the caret is held is the engine's to say; only the blinking is this element's.
            if (_engine.HasCaret) StartBlinking();
            else StopBlinking();

            InvalidateVisual();
        }

        private void OnRemarked(object? sender, EventArgs args) => InvalidateVisual();

        /// <summary>
        /// The engine's view moved or was sized again. While it stays inside what was painted round it last time, the picture is only slid — a
        /// move of no more than a screen or two, which drawing keeps exactly — and nothing is painted; once it leaves that, the content is painted
        /// again, measured from where the view now stands.
        /// </summary>
        private void OnViewMoved(object? sender, EventArgs args)
        {
            var origin = _engine.ViewOrigin;

            if (_painted is { } painted && _engine.OnScreen is { } view && painted.Contains(view))
            {
                Slide(origin);
                return;
            }

            // Until it is painted again, what was painted is slid as far as it goes; the paint measures from the view as it then stands.
            Slide(origin);
            InvalidateVisual();
        }

        /// <summary>Slides what was painted from <see cref="_paintedFrom"/> to stand under the view at <paramref name="origin"/>.</summary>
        private void Slide(LayoutVector origin)
        {
            var (x, y) = ((_paintedFrom.X - origin.X) * Scale, (_paintedFrom.Y - origin.Y) * Scale);
            if (_slid.X == x && _slid.Y == y) return;

            _slid.X = x;
            _slid.Y = y;
        }

        /// <summary>
        /// Where the engine's view stood when what is on the element was painted, in the content's own units — what everything drawn, and every
        /// point on the element, is measured from (<see cref="ViewShift"/>). Nought for content shown whole.
        /// </summary>
        private LayoutVector _paintedFrom;

        /// <summary>How far what was painted is slid to stand under the view as it now stands — a screen or two at most.</summary>
        private readonly TranslateTransform _slid = new();

        /// <summary>
        /// How far along the page is drawn from where it stands: minus where the engine's view stood when it was painted
        /// (<see cref="_paintedFrom"/>), where the content scrolls itself — so what is drawn stands within a screen or two of nought however far
        /// down a long document the view is — and nothing where the content is shown whole.
        /// </summary>
        private LayoutVector ViewShift => new(-_paintedFrom.X, -_paintedFrom.Y);

        private void OnRevealing(object? sender, LayoutRect shown) => _engine.BringOnto(shown);

        /// <summary>
        /// The engine asks for a stretch of content shown whole, in the content's own units, to be brought onto the screen of whatever holds this
        /// (<see cref="ContentEngine.BringOnto"/>).
        /// </summary>
        private void OnBringing(object? sender, LayoutRect box) =>
            BringIntoView(new Rect(box.X * Zoom, box.Y * Zoom, Math.Max(box.Width * Zoom, 1), Math.Max(box.Height * Zoom, 1)));

        /// <summary>The theme, for the ink, the accent and the two colours trouble is drawn in.</summary>
        private LayoutStyle Palette { get; set; }

        /// <summary>What is laid out. Always something: a builder always makes a layout.</summary>
        public Laid Laid => _engine.Laid;

        /// <summary>
        /// Nothing of its own to automation: the surface is the document a screen reader reads, and it puts the links of what this draws
        /// among its own children (<see cref="NexaTextSurfaceAutomationPeer"/>).
        /// </summary>
        protected override AutomationPeer? OnCreateAutomationPeer() => null;

        /// <summary>A place in the content's own units, on this element — the way back from <c>Unscaled</c>, measured from the view where there is one.</summary>
        internal Point FromContent(Point content)
        {
            var by = ViewShift;
            return new((content.X + by.X) * Scale, (content.Y + by.Y) * Scale);
        }

        /// <summary>A stretch of the content in its own units, on this element.</summary>
        internal Rect FromContent(Rect content) =>
            content.IsEmpty ? Rect.Empty : new Rect(FromContent(content.TopLeft), FromContent(content.BottomRight));

        /// <summary>A place in the content's own units, on this element.</summary>
        internal Point FromContent(LayoutPoint content) => FromContent(content.ToWpf());

        /// <summary>A stretch of the content in its own units, on this element.</summary>
        internal Rect FromContent(LayoutRect content) => FromContent(content.ToWpf());

        /// <summary>The editing model — source, caret, selection, and what is shown as written.</summary>
        private EditState State => _engine.State;

        /// <summary>The surface this draws for.</summary>
        private readonly NexaTextSurface _owner;

        /// <summary>What lays the content out and holds it as it is being written — see <see cref="ContentEngine"/>.</summary>
        private readonly ContentEngine _engine;



        // ── Shape and colour ────────────────────────────────────────────────────

        /// <summary>
        /// How large the content is drawn, as a multiple of its natural size. Magnification, and nothing else: the
        /// content is laid out into the room it has, at its own standard size, and scaled as it is painted. So
        /// zooming settles nothing about the layout — the same tree, the same line breaks, drawn larger.
        ///
        /// <para>
        /// A render scale, not a bitmap one. The transform goes on the drawing context, so text and every other mark
        /// is drawn at the size it ends up, and a pointer coming the other way is divided back (<c>Unscaled</c>).
        /// </para>
        /// <para>
        /// How big the content itself is set — a formula's text size, a score's staff size — is a different question
        /// with a different answer: that is a fact about the content, and it reaches the builder as one.
        /// </para>
        /// </summary>
        public double Zoom { get; set; } = 1.0;

        /// <summary>The render scale, kept somewhere a reader could plausibly want to be.</summary>
        private double Scale => Math.Clamp(Zoom, 0.2, 4.0);

        /// <summary>How far a selection wash reaches past the ink it marks — a box the exact size of a glyph reads poorly as "selected" (a selected <c>i</c> needs the wash over the line box, not its own outline).</summary>
        private const double WashPad = 2.0;

        /// <summary>
        /// Whether content given no width at all is laid out with none to keep to — a diagram at its own size however wide it
        /// comes to, and a paragraph on one line — rather than in the room a page of reading is set in. For a host that is the
        /// whole of a canvas the reader pans and zooms, which fits what it is shown itself; anywhere else what is given no width is
        /// still read as a page.
        /// </summary>
        public bool UnlimitedWidth { get; set; }

        

        /// <summary>A translucent wash from the theme accent, falling back to the highlight token.</summary>
        private static Brush Wash(LayoutStyle palette)
        {
            if (palette.Accent.Brush() is not SolidColorBrush accent) return palette.Marked.Brush();

            var brush = new SolidColorBrush(Color.FromArgb(0x3A, accent.Color.R, accent.Color.G, accent.Color.B));
            brush.Freeze();
            return brush;
        }

        // ── The caret ───────────────────────────────────────────────────────────



        /// <summary>Blinks the caret. Runs only while this content holds the caret and is torn down on unload, so a page of them leaves no timers behind.</summary>
        private void StartBlinking()
        {
            _caretVisible = true;
            if (_blink is not null) { _blink.Stop(); _blink.Start(); return; }

            _blink = new DispatcherTimer(BlinkRate, DispatcherPriority.Normal, OnBlink, Dispatcher);
            _blink.Start();
        }

        private void StopBlinking()
        {
            _blink?.Stop();
            _blink = null;
            _caretVisible = true;
        }

        private void OnBlink(object? sender, EventArgs e)
        {
            if (!_engine.HasCaret) { StopBlinking(); return; }
            _caretVisible = !_caretVisible;
            InvalidateVisual();
        }

        /// <summary>Shows the caret and restarts the cycle — it must never be mid-blink while you type.</summary>
        private void HoldCaretVisible()
        {
            if (!_engine.HasCaret) return;
            _caretVisible = true;
            _blink?.Stop();
            _blink?.Start();
        }

        // ── Pointer, driven by the host ─────────────────────────────────────────



        /// <summary>
        /// A press at a point on this content, held with <paramref name="modifiers"/> — taken by the engine as what it means
        /// there. True where the content took it; false where the press landed on nothing of it, which whatever shows the
        /// content may want for itself.
        /// </summary>
        public bool BeginPointerSelect(Point pointInElement, ModifierKeys modifiers)
        {
            _pressedAt = pointInElement;

            if (!_engine.Input(new ContentPress(Unscaled(pointInElement), 1, WpfInput.Held(modifiers)))) return false;

            _pressing = true;
            return true;
        }

        /// <summary>
        /// What the pointer is over <paramref name="at"/>: a hand over a piece that answers to a press, saying what it leads to; otherwise what
        /// the engine says is there, and whatever that piece says while it is pointed at (<see cref="ContentEngine.PointedAt"/>).
        /// </summary>
        private Cursor Pointing(LayoutPoint at)
        {
            if (Offered(at, LayoutGesture.Click) is { } act)
            {
                Tip(act.Intent.Tip ?? act.Intent.Target);
                return Cursors.Hand;
            }

            var (shape, tip) = _engine.PointedAt(at);
            Tip(tip);

            return WpfInput.Pointer(shape);
        }

        /// <summary>What the piece under the pointer says while it is pointed at (<see cref="Tip"/>); null where it says nothing.</summary>
        public string? Saying { get; private set; }

        /// <summary>
        /// Says <paramref name="says"/> beside the pointer once it has rested there, or takes what was said away.
        ///
        /// <para>
        /// <strong>Opened here rather than left to <see cref="FrameworkElement.ToolTip"/>.</strong> WPF looks for a tip only when
        /// the pointer crosses onto another element, and a whole document is one element — so a tip that changes as the pointer
        /// moves along the words would never be looked for. The element keeps a tip of its own instead, and opens it once the
        /// pointer has rested on what says it for as long as any tip waits.
        /// </para>
        /// </summary>
        private void Tip(string? says)
        {
            if (Equals(Saying, says)) return;

            Saying = says;
            _resting?.Stop();
            if (_tip is not null) _tip.IsOpen = false;

            if (says is null) return;

            _resting ??= Resting();
            _resting.Start();
        }

        /// <summary>What waits for the pointer to rest before the tip is opened.</summary>
        private DispatcherTimer Resting()
        {
            var resting = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(ToolTipService.GetInitialShowDelay(this)),
            };

            resting.Tick += (_, _) =>
            {
                resting.Stop();
                if (Saying is not { } says || !IsMouseOver) return;

                _tip ??= new ToolTip { PlacementTarget = this, Placement = PlacementMode.Mouse };
                _tip.Content = says;
                _tip.IsOpen = true;
            };

            return resting;
        }

        private DispatcherTimer? _resting;
        private ToolTip? _tip;

        /// <summary>What the pointer is over a point on this content: a bar only where something can be written in.</summary>
        public Cursor? PointerCursor(Point pointInElement) => Pointing(Unscaled(pointInElement));

        /// <summary>The pieces that answer to a gesture and are covered by what is picked out (<see cref="ContentEngine.ActsSelected"/>).</summary>
        private IReadOnlyList<LayoutPiece> Selected() => _engine.ActsSelected();

        /// <summary>The pointer moved while pressed.</summary>
        public void ExtendPointerSelect(Point pointInElement)
        {
            // A click is not a drag. The pointer moves a pixel or two under any real hand, and treating that
            // as a selection meant clicking after a number selected it — so the next key typed replaced the
            // number instead of following it.
            if (!_pressing || !HasDragged(pointInElement)) return;

            _engine.Input(new ContentDrag(Unscaled(pointInElement)));
        }

        /// <summary>
        /// Whether the pointer has moved far enough from the press for this to be a drag rather than a click.
        /// The system's own thresholds, so it matches every other drag the reader makes.
        /// </summary>
        private bool HasDragged(Point pointInElement) =>
            Math.Abs(pointInElement.X - _pressedAt.X) >= SystemParameters.MinimumHorizontalDragDistance
            || Math.Abs(pointInElement.Y - _pressedAt.Y) >= SystemParameters.MinimumVerticalDragDistance;

        /// <summary>The press was let go.</summary>
        public void EndPointerSelect()
        {
            _pressing = false;

            _engine.Input(new ContentRelease());
        }

        /// <summary>Two presses at a point on this content — taken by the engine as what they mean there.</summary>
        public bool PointerDoubleClick(Point pointInElement) => _engine.Input(new ContentPress(Unscaled(pointInElement), 2));

        /// <summary>How far one notch of the wheel slides a box sideways, in the content's own units.</summary>
        private const double SlidePerNotch = 48;

        /// <summary>
        /// The wheel turned sideways over a point on this content, <paramref name="notches"/> notches towards the end of its lines — a touchpad's
        /// sweep being parts of one — taken by the engine as a slide of the box there. False where nothing there slides.
        /// </summary>
        public bool PointerSlid(Point pointInElement, double notches) =>
            _engine.Input(new ContentSlide(Unscaled(pointInElement), notches * SlidePerNotch));

        /// <inheritdoc />
        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);

            if (!e.Handled && WheeledSideways(e)) e.Handled = true;
        }

        /// <summary>
        /// The wheel turned with Shift held, which turns it sideways as it does everywhere on Windows — turned up, back towards the start of the
        /// lines — taken as a slide of the box under the pointer. Whether a box slid.
        /// </summary>
        internal bool WheeledSideways(MouseWheelEventArgs e) =>
            Keyboard.Modifiers == ModifierKeys.Shift && PointerSlid(e.GetPosition(this), -e.Delta / (double)Mouse.MouseWheelDeltaForOneLine);

        /// <summary>The window this is shown in, while it hands this the wheel turned sideways — which WPF hands nothing.</summary>
        private HwndSource? _sideways;

        /// <summary>What Windows says when the wheel is tilted, or a touchpad swept, sideways.</summary>
        private const int WmMouseHWheel = 0x020E;

        /// <summary>Listens to the window this is shown in for the wheel turned sideways.</summary>
        private void HookSideways()
        {
            if (_sideways is not null || PresentationSource.FromVisual(this) is not HwndSource window) return;

            _sideways = window;
            window.AddHook(Sideways);
        }

        /// <summary>Stops listening for the wheel turned sideways.</summary>
        private void UnhookSideways()
        {
            _sideways?.RemoveHook(Sideways);
            _sideways = null;
        }

        /// <summary>The wheel turned sideways while the pointer is over this content: the box under it slid, tilted right being towards the end of its lines.</summary>
        private IntPtr Sideways(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message != WmMouseHWheel || handled || !IsMouseOver) return IntPtr.Zero;

            var delta = (short)((wParam.ToInt64() >> 16) & 0xFFFF);
            if (PointerSlid(Mouse.GetPosition(this), delta / (double)Mouse.MouseWheelDeltaForOneLine)) handled = true;

            return IntPtr.Zero;
        }

        /// <summary>What the piece under a point means by <paramref name="gesture"/>, or null where nothing there means anything by it.</summary>
        private LayoutAct? Offered(LayoutPoint at, LayoutGesture gesture) => _engine.Offered(at, gesture);

        /// <summary>Whether the host answered the gesture, which is the end of it.</summary>
        private bool Answered(LayoutAct act) => _engine.Answered(act);

        /// <summary>What the host offers where a gesture landed, beside what the content itself offers.</summary>
        private IReadOnlyList<LayoutIntent> Hosted(LayoutAct act) => _engine.Hosted(act);

        /// <summary>What the language drawn at a point on the content offers there — see <see cref="ContentEngine.Asked"/>.</summary>
        private IReadOnlyList<MiniRibbonControl> Asked(LayoutPoint at) => _engine.Asked(at);

        /// <summary>Uses a control of the ribbon opened at a point, its callback run against the content as it stands — see <see cref="ContentEngine.Used"/>.</summary>
        private bool Use(LayoutPoint at, Func<ContentEdit, ContentChange?> made) => _engine.Used(at, made);

        // Hosted in a plain panel (the read-only markdown view), the element does get its own mouse events.
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            Tip(null);
            if (e.ClickCount == 2) { PointerDoubleClick(e.GetPosition(this)); return; }

            // Claimed only where the content took the press, so a press it made nothing of is left unhandled and uncaptured
            // for whatever shows the content — which is how a viewport knows it may pan from there. Capturing regardless and
            // then losing it to the host is what left the drag going with no button-up ever coming to end it.
            // With the keys held as it was pressed: Ctrl adds what it lands on to what is picked out, and Shift picks out to it.
            if (!BeginPointerSelect(e.GetPosition(this), Keyboard.Modifiers)) return;

            CaptureMouse();
            e.Handled = true;
        }

        /// <summary>
        /// The capture taken away, by a host that has decided the gesture is its own after all. The press is over as far as
        /// this content goes: the button-up will be delivered to whoever holds the capture, so without this the drag would
        /// run on and every later move would extend a selection nobody started.
        /// </summary>
        internal void LetGo()
        {
            if (_pressing) EndPointerSelect();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            // The pointer says what can be done where it is: a bar over what can be written in, an arrow over a wedge of a
            // pie, a barcode, a staff line — drawing nobody types into.
            Cursor = Pointing(Unscaled(e.GetPosition(this)));
            ForceCursor = true;

            var over = Unscaled(e.GetPosition(this));
            _engine.Input(new ContentHover(over));

            // The corner is faint until the pointer is on it, and whole once it is.
            var onCorner = _engine.OnCorner(over);
            if (onCorner != _onCorner) { _onCorner = onCorner; InvalidateVisual(); }

            if (_pressing) ExtendPointerSelect(e.GetPosition(this));
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (IsMouseCaptured) ReleaseMouseCapture();
            EndPointerSelect();
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            Tip(null);

            _onCorner = false;
            _engine.Input(new ContentHover(null));
        }

        // ── Applying an edit ────────────────────────────────────────────────────

        /// <summary>Lays the content out again, because something outside it changed.</summary>
        public void Refresh()
        {
            _engine.Refresh();
            InvalidateMeasure();
            InvalidateVisual();
        }

        /// <summary>A picture of the content at its shown size/density, with nothing drawn only for the writer: no caret, selection, hole, trouble squiggle or raw-typed text.</summary>
        /// <param name="ground">What it is drawn on, or null for nothing behind what the content draws.</param>
        public BitmapSource Picture(Brush? ground = null)
        {
            var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            // Through the engine's own runner, so a language that falls over costs the picture its drawing rather than the window.
            var laid = _engine.LaidOut(State with { Selected = null, Raw = null }, readOnly: true);
            var size = new Size(Math.Max(1, Math.Ceiling(laid.Size.Width * Scale)), Math.Max(1, Math.Ceiling(laid.Size.Height * Scale)));

            var drawing = new DrawingVisual();
            using (var dc = drawing.RenderOpen())
            {
                if (ground is not null) dc.DrawRectangle(ground, null, new Rect(size));

                var scaled = Math.Abs(Scale - 1.0) > 0.001;
                if (scaled) dc.PushTransform(new ScaleTransform(Scale, Scale));
                WpfPainter.Paint(dc, laid.Root, Palette.Text.Brush());
                if (scaled) dc.Pop();
            }

            var picture = new RenderTargetBitmap((int)Math.Ceiling(size.Width * pixelsPerDip), (int)Math.Ceiling(size.Height * pixelsPerDip),
                                                 96 * pixelsPerDip, 96 * pixelsPerDip, PixelFormats.Pbgra32);
            picture.Render(drawing);
            picture.Freeze();
            return picture;
        }

        // ── Layout and painting ─────────────────────────────────────────────────

        /// <summary>The width the content is laid in while what holds it slides sideways (<see cref="ContentEngine.SlidingRoom"/>).</summary>
        internal double? SlidingRoom
        {
            get => _engine.SlidingRoom;
            set => _engine.SlidingRoom = value;
        }

        /// <summary>A point in this element's own pixels as a point in the content, measured from the view where there is one.</summary>
        internal LayoutPoint InContent(Point pointInElement) => Unscaled(pointInElement);

        protected override Size MeasureOverride(Size availableSize)
        {
            var room = _engine.RoomOffered(availableSize.Width, UnlimitedWidth);

            _measuring = true;
            try { _engine.Fit(room); }
            finally { _measuring = false; }

            // While something is being carried, what is on screen is what it would become, so that is what has
            // to fit — otherwise the preview is clipped at the settled content's width.
            var size = _engine.Preview?.Laid.Size ?? Laid.Size;
            var (wide, tall) = (Math.Ceiling(size.Width * Scale), Math.Ceiling(size.Height * Scale));

            // Content that scrolls itself is as large as its view, which it draws the part of the page under: as large as it is given.
            if (_engine.Scrolls)
                return new Size(double.IsPositiveInfinity(availableSize.Width) ? wide : availableSize.Width,
                                double.IsPositiveInfinity(availableSize.Height) ? tall : availableSize.Height);

            return new Size(wide, tall);
        }

        /// <summary>Content that scrolls itself tells the engine how large its view is, in the content's own units.</summary>
        protected override Size ArrangeOverride(Size finalSize)
        {
            if (_engine.Scrolls) _engine.ViewSized(finalSize.Width / Scale, finalSize.Height / Scale);

            return finalSize;
        }

        protected override void OnRender(DrawingContext dc)
        {
            // A transparent fill makes the whole element hit-testable, gaps between glyphs included — and, for content that scrolls itself, the
            // screen above and below it that is painted with it, which a slide can bring under the view before it is painted again.
            var (wide, tall) = (RenderSize.Width, RenderSize.Height);
            dc.DrawRectangle(Brushes.Transparent, null, _engine.Scrolls ? new Rect(0, -tall, wide, tall * 3) : new Rect(0, 0, wide, tall));

            // Everything below is in the content's own coordinates. The scale is pushed once, here, so nothing
            // that reads the tree has to know about it — and a pointer coming the other way is divided by it.
            var scaled = Math.Abs(Scale - 1.0) > 0.001;
            if (scaled) dc.PushTransform(new ScaleTransform(Scale, Scale));

            // Measured from where the view stands as it is painted — whatever asked for the paint — and slid back under it: see ViewShift.
            _paintedFrom = _engine.ViewOrigin;
            Slide(_paintedFrom);
            var by = ViewShift;

            if (_engine.Preview is { } preview) PaintPreview(dc, preview.Laid, by);
            else PaintContent(dc, by);

            // Over everything, the buttons in the corner of the block the pointer is over.
            if (_engine.Corner is { } corner)
            {
                if (!_onCorner) dc.PushOpacity(Faint);
                WpfPainter.Paint(dc, corner.Root, Palette.Text.Brush(), by: by);
                if (!_onCorner) dc.Pop();
            }

            if (scaled) dc.Pop();
        }

        /// <summary>How thick the outline round what a carry would go into is drawn, and how far outside it.</summary>
        private const double MarkThickness = 2;

        /// <summary>The content, and everything drawn over it, measured from where the page is drawn from (<paramref name="by"/>).</summary>
        private void PaintContent(DrawingContext dc, LayoutVector by)
        {
            var laid = Laid;
            var state = State;

            // Only what is near the part on screen, where something says which part that is — in the content's own units, which is what the
            // tree is measured in.
            var shown = _engine.OnScreen is { } showing ? showing.ToWpf() : (Rect?)null;

            _painted = shown is { } near ? WpfPainter.Around(near).ToLayout() : null;
            WpfPainter.Paint(dc, laid.Root, Palette.Text.Brush(), shown, by);

            // One shape for the whole selection, joined across the spacing between what it holds — and not one box
            // around it all: a column of a matrix washed from its first cell to its last would highlight the lot.
            // Only what is near the screen of it: a selection running down a long document is washed where it can be seen.
            if (state.HasSelection && laid.Root.Wash(state.Selection, WashPad, _painted, by) is WpfShape washed) dc.DrawGeometry(_wash, null, washed.Geometry);

            // What of content a binding supplied is picked out stands for no source, so it is washed piece by piece —
            // over the shape it stands in where it has one, as a range of source is (see RangeRegions). A box is right
            // for a box, and wrong for an arrow: the box round a diagonal one is mostly not the arrow.
            foreach (var picked in _engine.PickedWhole)
            {
                if (picked.OnPage(by) is WpfShape standing) dc.DrawGeometry(_wash, null, standing.Geometry);
                else if (picked.Ink() is { IsEmpty: false } ink) dc.DrawRectangle(_wash, null, Rect.Inflate(LayoutRect.Offset(ink, by).ToWpf(), WashPad, WashPad));
            }

            Waves(dc, by);

    
            PaintMarks(dc, laid, state, by);

            // What a carry would go into, outlined on the content as it stands: the drop is chosen against what is on screen.
            if (_engine.Marking is { } marked)
                dc.DrawRectangle(null, new Pen(Palette.Accent.Brush(), MarkThickness), Rect.Inflate(LayoutRect.Offset(marked, by).ToWpf(), MarkThickness, MarkThickness));

            if (!_engine.ShowsCaret || !_caretVisible) return;

            // Where the engine says the carets stand: where something carried would land, and a caret on every line of a block of columns.
            foreach (var caret in _engine.CaretsShown()) DrawCaret(dc, caret.X + by.X, caret.Y + by.Y, caret.Height);
        }

        /// <summary>The theme token the line the caret is on is washed in.</summary>
        private const string CaretLineToken = "TextSwatch.CurrentLine";

        /// <summary>Whether the line the caret is on is washed across the page's width, as a code editor shows where it is writing.</summary>
        internal bool HighlightsCaretLine
        {
            get => _highlightsCaretLine;
            set
            {
                if (_highlightsCaretLine == value) return;

                _highlightsCaretLine = value;
                InvalidateVisual();
            }
        }

        private bool _highlightsCaretLine;

        /// <summary>
        /// The marks laid over the view of the document (<see cref="ContentEditor.Marks"/>), each drawn as it says in the ink its token is in the
        /// theme — asked only about the stretch near the screen (<see cref="ContentEngine.MarksNear"/>) — and, first, the line the caret is on where
        /// that is washed.
        /// </summary>
        private void PaintMarks(DrawingContext dc, Laid laid, EditState state, LayoutVector by)
        {
            if (_engine.NearScreen(_painted) is not { } near) return;

            var caretLine = HighlightsCaretLine && !state.HasSelection;
            var marks = _engine.MarksNear(near);
            if ((marks is null || marks.Count == 0) && !caretLine) return;

            // A wash across the page runs from its left edge on screen to past the end of its longest line, however far it has slid.
            var width = Math.Max(RenderSize.Width / Scale, laid.Size.Width + by.X);
            var inks = new Dictionary<string, Brush>(StringComparer.Ordinal);

            if (caretLine)
                foreach (var (top, tall) in _engine.RowsOfLines(state.Caret, state.Caret, near))
                    dc.DrawRectangle(Ink(inks, CaretLineToken, Palette.TextMuted), null, new Rect(0, top + by.Y, width, tall));

            if (marks is null || marks.Count == 0) return;

            Pen? hairline = null;

            foreach (var mark in marks)
            {
                switch (mark.Kind)
                {
                    case ContentMarkKind.Wash:
                        foreach (var run in LayoutQuery.Clusters(laid.Root.RangeRects(mark.Start, mark.Length), 0))
                            dc.DrawRectangle(Ink(inks, mark.Token, Palette.Marked), null, LayoutRect.Offset(run, by).ToWpf());
                        break;

                    case ContentMarkKind.Outline:
                        var pen = new Pen(Ink(inks, mark.Token, Palette.Accent), Math.Max(1, Palette.TextSize / 13.5));
                        pen.Freeze();
                        foreach (var run in LayoutQuery.Clusters(laid.Root.RangeRects(mark.Start, mark.Length), 0)) dc.DrawRectangle(null, pen, LayoutRect.Offset(run, by).ToWpf());
                        break;

                    case ContentMarkKind.Underbar:
                        if ((mark.Colour is { } colour ? Colour(colour) : Named(inks, mark.Token)) is not { } bar) break;

                        // Edged by a hairline, so a white or nearly clear colour is still a mark rather than nothing.
                        hairline ??= Hairline(Ink(inks, "BorderBrush", Palette.TextMuted));
                        var thick = Math.Max(2, Palette.TextSize / 6.75);
                        foreach (var run in laid.Root.RangeRects(mark.Start, mark.Length))
                            dc.DrawRectangle(bar, hairline, new Rect(run.X + by.X, run.Y + by.Y + run.Height - thick, run.Width, thick));
                        break;

                    case ContentMarkKind.LineWash or ContentMarkKind.Veil:
                        var ground = Ink(inks, mark.Token, Palette.TextMuted);
                        foreach (var (top, tall) in _engine.RowsOfLines(mark.Start, mark.End, near))
                            dc.DrawRectangle(ground, null, new Rect(0, top + by.Y, width, tall));
                        break;
                }
            }
        }

        /// <summary>The brush <paramref name="token"/> names in the theme — <paramref name="fallback"/> where it names none — found once a paint.</summary>
        private Brush Ink(Dictionary<string, Brush> found, string token, LayoutInk fallback)
        {
            if (found.TryGetValue(token, out var known)) return known;

            return found[token] = TryFindResource(token) as Brush ?? fallback.Brush();
        }

        /// <summary>A colour the document names, as a brush.</summary>
        private static Brush Colour(uint argb)
        {
            var brush = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
            brush.Freeze();

            return brush;
        }

        /// <summary>What the theme names <paramref name="token"/> — a brush, or a colour — or null where it names nothing so.</summary>
        private Brush? Named(Dictionary<string, Brush> found, string token)
        {
            if (found.TryGetValue(token, out var known)) return known;

            var named = TryFindResource(token) switch
            {
                Brush brush => brush,
                Color colour => Colour((uint)((colour.A << 24) | (colour.R << 16) | (colour.G << 8) | colour.B)),
                _ => null,
            };

            if (named is not null) found[token] = named;
            return named;
        }

        /// <summary>A hairline in <paramref name="ink"/>.</summary>
        private static Pen Hairline(Brush ink)
        {
            var pen = new Pen(ink, 0.6);
            pen.Freeze();

            return pen;
        }

        /// <summary>
        /// A wave under whatever could not be read, drawn over the content rather than instead of it: the parts that did read are still worth looking
        /// at, and the reader needs to see which part is not. Only the waves the engine says are near what is painted (<see cref="ContentEngine.WavesNear"/>),
        /// each measured from where the page is drawn from (<paramref name="by"/>).
        /// </summary>
        private void Waves(DrawingContext dc, LayoutVector by)
        {
            foreach (var wave in _engine.WavesNear(_painted))
                dc.DrawGeometry(null, wave.Severity == LayoutSeverity.Error ? ErrorWave : WarningWave,
                                Squiggle.Under(wave.Runs.Select(run => LayoutRect.Offset(run, by).ToWpf())));
        }
        /// <summary>What a wave is drawn with, in the colour of what it is under.</summary>
        private Pen ErrorWave => _errorPen ??= Frozen(new Pen(Palette.Danger.Brush(), 1.0));
        private Pen WarningWave => _warningPen ??= Frozen(new Pen(Palette.Warning.Brush(), 1.0));
        private Pen? _errorPen;
        private Pen? _warningPen;

        private static Pen Frozen(Pen pen)
        {
            pen.Freeze();
            return pen;
        }

        /// <summary>
        /// The part of the element on screen, in its own coordinates — what whatever scrolls it says it is showing — or null where
        /// all of it may be looked at. Only the blocks near it are painted, and the pictures kept of blocks far from it are let
        /// go, so a document costs about a screen of pictures however long it is.
        /// </summary>
        public Rect? OnScreen
        {
            get => _onScreen;
            set
            {
                if (_onScreen == value) return;
                _onScreen = value;

                _engine.OnScreen = value is { } seen ? new LayoutRect(seen.X / Scale, seen.Y / Scale, seen.Width / Scale, seen.Height / Scale) : null;

                // Painted again only once what is shown leaves what was painted round it last time.
                if (value is not { } shown || _painted is not { } painted
                    || !painted.Contains(new LayoutRect(shown.X / Scale, shown.Y / Scale, shown.Width / Scale, shown.Height / Scale)))
                    InvalidateVisual();
            }
        }

        private Rect? _onScreen;

        /// <summary>What was painted round what was shown, the last time anything was painted — in the content's own units.</summary>
        private LayoutRect? _painted;

        /// <summary>Draws the content as it would read after the drop, with the carried part in the accent colour — once it's merged in (braces, spacing and all) nothing else would distinguish it.</summary>
        private void PaintPreview(DrawingContext dc, Laid preview, LayoutVector by)
        {
            WpfPainter.Paint(dc, preview.Root, Palette.Text.Brush(), by: by);

            // Over the top rather than instead of: painting all of it and then the carried part again is what
            // keeps this to two calls, and the second colour is the one that shows.
            foreach (var piece in _engine.PiecesCarried())
                WpfPainter.PaintOne(dc, piece, Palette.Accent.Brush(), by);
        }

        /// <summary>The caret itself. One place, so content that is empty draws the same one as any other.</summary>
        private void DrawCaret(DrawingContext dc, double x, double y, double height) =>
            dc.DrawLine(CaretPen, new Point(x, y), new Point(x, y + Math.Max(height, 1)));

        /// <summary>What the caret is drawn with, in the accent.</summary>
        private Pen CaretPen => _caretPen ??= Frozen(new Pen(Palette.Accent.Brush(), 1.4));
        private Pen? _caretPen;

        /// <summary>A point in the element's own pixels, read as a point in the content's — on the page, where the view stands over part of it.</summary>
        private LayoutPoint Unscaled(Point point)
        {
            var by = ViewShift;
            return Math.Abs(Scale - 1.0) < 0.001
                ? new LayoutPoint(point.X - by.X, point.Y - by.Y)
                : new LayoutPoint((point.X / Scale) - by.X, (point.Y / Scale) - by.Y);
        }

        /// <summary>
        /// The mini ribbon a right-click opens where the pointer is: what the piece under it answers to, what the language drawn there
        /// offers and the clipboard's ways it allows, and what the host adds — or, where the press landed inside a selection, only what
        /// every chosen piece answers to, so a control appears when it means the same thing for all of them.
        /// </summary>
        public FrameworkElement? BuildRibbon(Point? at = null)
        {
            if (at is not { } pointer) return null;

            var where = Unscaled(pointer);
            var over = Selected();
            var under = Offered(where, LayoutGesture.ContextMenu) ?? Offered(where, LayoutGesture.Click);

            // A press outside what is picked out means the thing it landed on, which is what every editor does.
            if (under is { } one && !over.Any(piece => piece.At == one.Piece.At)) over = [one.Piece];

            // Over words that answer to nothing themselves, the ribbon is still about where the caret is: what the content
            // and the host offer there.
            if (over.Count == 0 && Laid.Root.PieceAt(where) is { Exists: true } there) over = [there];
            if (over.Count == 0) return null;

            var act = new LayoutAct(LayoutGesture.ContextMenu, under?.Intent ?? default, over[0],
                                    over[0].Naming(), over[0].Naming().TreePart(), over, where);

            var controls = Shared(over).Select(intent => Answering(intent, over, where))
                .Concat(Asked(where))
                .Concat(Hosted(act).Select(intent => Answering(intent, over, where)))
                .DistinctBy(control => control.Id)
                .ToList();

            return controls.Count == 0 ? null : new DiagramRibbon(controls, made => Use(where, made));
        }

        /// <summary>What every one of <paramref name="over"/> offers, by verb, in the order the first of them says it.</summary>
        private static List<LayoutIntent> Shared(IReadOnlyList<LayoutPiece> over)
        {
            var first = Offers(over[0]);
            return [.. first.Where(offer => over.All(piece => Offers(piece).Any(other => other.Verb == offer.Verb)))];
        }

        /// <summary>Everything a piece says can be done to it: what a press on it means.</summary>
        private static IEnumerable<LayoutIntent> Offers(LayoutPiece piece) =>
            LayoutAnswers.Offer(piece.Acts?.Click) is { } press ? [press] : [];

        /// <summary>
        /// A button for what a piece answers to, or the host adds: pressed, it is told to each piece it was offered for, or — where no piece
        /// offered it, because the host did — once, for where the ribbon was opened. Answered by whoever hosts the content, so it writes
        /// nothing itself.
        /// </summary>
        private MiniRibbonButton Answering(LayoutIntent meant, IReadOnlyList<LayoutPiece> over, LayoutPoint where) =>
            new(meant.Verb, RibbonMarks.Names(meant), _ =>
            {
                var told = false;

                foreach (var piece in over)
                    if (Offers(piece).FirstOrDefault(offer => offer.Verb == meant.Verb) is { Verb.Length: > 0 } theirs)
                    {
                        var part = piece.Naming();
                        Answered(new LayoutAct(LayoutGesture.ContextMenu, theirs, piece, part, part.TreePart(), over, where));
                        told = true;
                    }

                if (!told && over.Count > 0)
                {
                    var named = over[0].Naming();
                    Answered(new LayoutAct(LayoutGesture.ContextMenu, meant, over[0], named, named.TreePart(), over, where));
                }

                return null;
            }) { Shape = RibbonMarks.Marked(WpfMedium.OnThisThread, meant) };
    }
}
