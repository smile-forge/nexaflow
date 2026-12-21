using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;

namespace Nexaflow.Visuals.Avalonia.Text.Surface;

public sealed partial class NexaTextSurface
{
    /// <summary>
    /// Shows content being written and passes on what the reader does to it: paints what the engine laid — with the caret, what is picked
    /// out and the wave under what could not be read — and hands every press, drag and wheel to the engine, which holds the content, its
    /// reading, its layout and the state of writing it (<see cref="ContentEngine"/>).
    /// <para>
    /// The pointer gesture is split into <see cref="BeginPointerSelect"/> / <see cref="ExtendPointerSelect"/> / <see cref="EndPointerSelect"/>,
    /// which this element's own pointer handlers call, so a gesture can also be driven by position alone — through the surface, which is how
    /// tests press, drag and release with no pointer.
    /// </para>
    /// <para>
    /// The surface's and nothing else's: made once with the surface, following its engine once the surface has one, and drawn again in whatever the surface is drawn in
    /// (<see cref="Restyle"/>), so nothing outside the surface ever holds it.
    /// </para>
    /// </summary>
    private sealed class ShownArea : Control
    {
        private static readonly TimeSpan BlinkRate = TimeSpan.FromMilliseconds(600);

        private IBrush _wash;

        private DispatcherTimer? _blink;
        private bool _caretVisible = true;

        /// <summary>Set while the element is being measured, when laying out again needs no second measure.</summary>
        private bool _measuring;

        private Point _pressedAt;

        /// <summary>The pointer a held press captured, so a move far enough from it is a drag and a release lets it go.</summary>
        private IPointer? _pressing;

        /// <summary>How faint the corner is until the pointer is on it.</summary>
        private const double Faint = 0.55;

        /// <summary>Draws for <paramref name="owner"/>, whose engine holds the content, its layout and the state of writing it.</summary>
        /// <param name="palette">The theme it is drawn in, until the surface says another (<see cref="Restyle"/>).</param>
        public ShownArea(NexaTextSurface owner, LayoutStyle palette)
        {
            _owner = owner;

            Palette = palette;
            _wash = Wash(palette);


            RenderTransform = _slid;

            Cursor = new Cursor(StandardCursorType.Ibeam);

            // Never take keyboard focus: the surface holding this element takes it and hands every key to the engine (NexaTextSurface.Keys), so
            // focus stays on one control whichever piece of the content was pressed.
            Focusable = false;

            // The tip is this element's to open, once the pointer rests: see Tip.
            ToolTip.SetServiceEnabled(this, false);
            ToolTip.SetPlacement(this, PlacementMode.Pointer);
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            StopBlinking();
            Tip(null);
            base.OnDetachedFromVisualTree(e);
        }

        /// <summary>
        /// Drawn in <paramref name="palette"/> from now on — the theme changed, the size text is set at, the screen's pixels — over the same
        /// engine, so what it shows is kept.
        /// </summary>
        public void Restyle(LayoutStyle palette)
        {
            if (Equals(Palette, palette)) return;

            Palette = palette;
            _wash = Wash(palette);
            _errorPen = _warningPen = _caretPen = null;

            InvalidateMeasure();
            Repaint();
        }

        /// <summary>
        /// What the engine says changed, shown: measured again where it was laid again, the caret's blinking started or stopped, what was
        /// painted slid under a moved view, a stretch brought onto the screen of whatever holds this, the pointer's shape and tip where it comes
        /// onto something else, and painted again where anything drawn is different.
        /// </summary>
        private void OnChanged(object? sender, ContentChanges changes)
        {
            if (changes.Has(ContentChanged.Laid)) OnLaid();
            if (changes.Has(ContentChanged.CaretTaken)) OnCaretTaken();
            if (changes.Has(ContentChanged.View)) OnViewMoved();
            if (changes.Has(ContentChanged.Bring)) OnBringing(changes.Bring);
            if (changes.Has(ContentChanged.Pointer)) OnPointer(changes.Pointer);

            // Never blinked out mid-keystroke.
            if (changes.Has(ContentChanged.Typed)) HoldCaretVisible();
            if (changes.Has(ContentChanged.Drawn | ContentChanged.Marks)) Repaint();
        }

        /// <summary>The pointer came onto something else: the shape the engine says, and what it says beside it once it has rested there.</summary>
        private void OnPointer(ContentPointer pointer)
        {
            Cursor = AvaloniaInput.Pointer(pointer.Shape);
            Tip(pointer.Tip);
        }

        private void OnLaid()
        {
            if (!_measuring) InvalidateMeasure();

            // Laid out again, so the links a screen reader was told of are not the ones there now.
            _owner._peer?.Relaid();
        }

        private void OnCaretTaken()
        {
            // Whether the caret is held is the engine's to say; only the blinking is this element's.
            if (Engine.HasCaret) StartBlinking();
            else StopBlinking();

            Repaint();
        }

        /// <summary>
        /// The engine's view moved or was sized again. While it stays inside what was painted round it last time, the picture is only slid — a
        /// move of no more than a screen or two, which drawing keeps exactly — and nothing is painted; once it leaves that, the content is
        /// painted again, measured from where the view now stands.
        /// </summary>
        private void OnViewMoved()
        {
            var origin = Engine.View.Origin;

            if (_painted is { } painted && Engine.View.OnScreen is { } view && painted.Contains(view))
            {
                Slide(origin);
                return;
            }

            Repaint();
        }

        /// <summary>Slides what was painted from <see cref="_paintedFrom"/> to stand under the view at <paramref name="origin"/>.</summary>
        private void Slide(LayoutVector origin)
        {
            var magnification = Engine.View.Magnification;
            var (x, y) = ((_paintedFrom.X - origin.X) * magnification, (_paintedFrom.Y - origin.Y) * magnification);
            if (_slid.X == x && _slid.Y == y) return;

            _slid.X = x;
            _slid.Y = y;
        }

        /// <summary>
        /// Paints the content again, measured from where the view stands now: what is painted is anchored there and its slide taken back to
        /// nought here, before the render pass, so the picture and the slide that moves it change together in one frame. The render pass only
        /// paints — a visual that changed what is shown while it was being drawn is refused.
        /// </summary>
        public void Repaint()
        {
            // Nothing is painted before the surface's language is named: it has no engine to paint from yet.
            if (_owner._made is not { } engine) return;

            _paintedFrom = engine.View.Origin;
            Slide(_paintedFrom);
            InvalidateVisual();
        }

        /// <summary>
        /// Where the engine's view stood when what is on the element was painted, in the content's own units — what everything drawn, and every
        /// point on the element, is measured from (<see cref="ViewShift"/>). Nought for content shown whole.
        /// </summary>
        private LayoutVector _paintedFrom;

        /// <summary>How far what was painted is slid to stand under the view as it now stands — a screen or two at most.</summary>
        private readonly TranslateTransform _slid = new();

        /// <summary>How far what was painted is slid now, on this element.</summary>
        public Vector Slid => new(_slid.X, _slid.Y);

        /// <summary>
        /// How far along the page is drawn from where it stands: minus where the engine's view stood when it was painted (<see cref="_paintedFrom"/>),
        /// where the content scrolls itself — so what is drawn stands within a screen or two of nought however far down a long document the view
        /// is — and nothing where the content is shown whole.
        /// </summary>
        private LayoutVector ViewShift => new(-_paintedFrom.X, -_paintedFrom.Y);

        /// <summary>
        /// The engine asks for a stretch of content shown whole, in the content's own units, to be brought onto the screen of whatever holds this
        /// (<see cref="ContentEngine.BringOnto"/>).
        /// </summary>
        private void OnBringing(LayoutRect box) => this.BringIntoView(new Rect(box.X, box.Y, Math.Max(box.Width, 1), Math.Max(box.Height, 1)));

        /// <summary>The theme, for the ink, the accent and the two colours trouble is drawn in.</summary>
        private LayoutStyle Palette { get; set; }

        /// <summary>What is laid out. Always something: a builder always makes a layout.</summary>
        public Laid Laid => Engine.Frame.Laid;

        /// <summary>
        /// A place in the content's own units, on this element — the way back from <see cref="InContent"/>, measured from the view where there is
        /// one, drawn as large as the view magnifies it and standing in from the edge as far as the view centres it.
        /// </summary>
        internal Point FromContent(Point content)
        {
            var (by, magnification) = (ViewShift, Engine.View.Magnification);
            return new(((content.X + by.X) * magnification) + Engine.View.CentredBy, (content.Y + by.Y) * magnification);
        }

        /// <summary>A stretch of the content in its own units, on this element.</summary>
        internal Rect FromContent(LayoutRect content) =>
            content.IsEmpty ? default : new Rect(FromContent(new Point(content.Left, content.Top)), FromContent(new Point(content.Right, content.Bottom)));

        /// <summary>A place in the content's own units, on this element.</summary>
        internal Point FromContent(LayoutPoint content) => FromContent(content.ToAvalonia());

        /// <summary>The editing model — source, caret, selection, and what is shown as written.</summary>
        private EditState State => Engine.Editor.State;

        /// <summary>The surface this draws for.</summary>
        private readonly NexaTextSurface _owner;

        /// <summary>The surface's engine, once the surface has made it (<see cref="ShowsFrom"/>).</summary>
        private ContentEngine Engine => _owner.Engine;

        /// <summary>Follows <paramref name="engine"/>, the one the surface made once it was told the content's language, painting what it lays.</summary>
        internal void ShowsFrom(ContentEngine engine) => engine.Changed += OnChanged;

        // ── Shape and colour ────────────────────────────────────────────────────

        /// <summary>How far a selection wash reaches past the ink it marks — a box the exact size of a glyph reads poorly as "selected".</summary>
        private const double WashPad = 2.0;

        /// <summary>
        /// Whether content given no width at all is laid out with none to keep to — a diagram at its own size however wide it comes to, and a
        /// paragraph on one line — rather than in the room a page of reading is set in. For a host that is the whole of a canvas the reader pans
        /// and zooms, which fits what it is shown itself; anywhere else what is given no width is still read as a page.
        /// </summary>
        public bool UnlimitedWidth { get; set; }

        /// <summary>A translucent wash from the theme accent, falling back to the highlight token.</summary>
        private static IBrush Wash(LayoutStyle palette) =>
            palette.Accent.Brush() is ISolidColorBrush accent
                ? new ImmutableSolidColorBrush(Color.FromArgb(0x3A, accent.Color.R, accent.Color.G, accent.Color.B))
                : palette.Marked.Brush();

        // ── The caret ───────────────────────────────────────────────────────────

        /// <summary>Blinks the caret. Runs only while this content holds the caret and is torn down when it leaves the window, so a page of them leaves no timers behind.</summary>
        private void StartBlinking()
        {
            _caretVisible = true;
            if (_blink is not null)
            {
                _blink.Stop();
                _blink.Start();
                return;
            }

            _blink = new DispatcherTimer(BlinkRate, DispatcherPriority.Normal, OnBlink);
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
            if (!Engine.HasCaret)
            {
                StopBlinking();
                return;
            }

            _caretVisible = !_caretVisible;
            Repaint();
        }

        /// <summary>Shows the caret and restarts the cycle — it must never be mid-blink while you type.</summary>
        private void HoldCaretVisible()
        {
            if (!Engine.HasCaret) return;

            _caretVisible = true;
            _blink?.Stop();
            _blink?.Start();
        }

        // ── Pointer, driven by the host ─────────────────────────────────────────

        /// <summary>
        /// A press at a point on this content, held with <paramref name="modifiers"/> — taken by the engine as what it means there. True where
        /// the content took it; false where the press landed on nothing of it, which whatever shows the content may want for itself.
        /// </summary>
        internal bool BeginPointerSelect(Point pointInElement, KeyModifiers modifiers)
        {
            _pressedAt = pointInElement;

            return Engine.Input(new ContentPress(InContent(pointInElement), 1, AvaloniaInput.Held(modifiers)));
        }

        /// <summary>What the piece under the pointer says while it is pointed at (<see cref="Tip"/>); null where it says nothing.</summary>
        public string? Saying { get; private set; }

        /// <summary>
        /// Says <paramref name="says"/> beside the pointer once it has rested there, or takes what was said away.
        ///
        /// <para>
        /// <strong>Opened here rather than left to Avalonia's tip service.</strong> The service opens a tip when the pointer comes onto an
        /// element, and a whole document is one element — so a tip that changes as the pointer moves along the words would be opened once and
        /// never again. The element keeps a tip of its own instead, and opens it once the pointer has rested on what says it for as long as any
        /// tip waits.
        /// </para>
        /// </summary>
        private void Tip(string? says)
        {
            if (Equals(Saying, says)) return;

            Saying = says;
            _resting?.Stop();
            ToolTip.SetIsOpen(this, false);

            if (says is null) return;

            _resting ??= Resting();
            _resting.Start();
        }

        /// <summary>What waits for the pointer to rest before the tip is opened.</summary>
        private DispatcherTimer Resting()
        {
            var resting = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(ToolTip.GetShowDelay(this)) };

            resting.Tick += (_, _) =>
            {
                resting.Stop();
                if (Saying is not { } says || !IsPointerOver) return;

                ToolTip.SetTip(this, says);
                ToolTip.SetIsOpen(this, true);
            };

            return resting;
        }

        private DispatcherTimer? _resting;

        /// <summary>The pointer moved while pressed.</summary>
        internal void ExtendPointerSelect(Point pointInElement)
        {
            // A click is not a drag. The pointer moves a pixel or two under any real hand, and treating that as a selection meant clicking after
            // a number selected it — so the next key typed replaced the number instead of following it.
            if (!HasDragged(pointInElement)) return;

            Engine.Input(new ContentDrag(InContent(pointInElement)));
        }

        /// <summary>
        /// Whether the pointer has moved far enough from the press for this to be a drag rather than a click — Windows' own distances, so it
        /// matches every other drag the reader makes, and the WPF surface's.
        /// </summary>
        private bool HasDragged(Point pointInElement) => DragThreshold.Exceeded(_pressedAt, pointInElement);

        /// <summary>The press was let go.</summary>
        public void EndPointerSelect()
        {
            _pressing = null;
            Engine.Input(new ContentRelease());
        }

        /// <summary>Two presses at a point on this content — taken by the engine as what they mean there.</summary>
        internal bool PointerDoubleClick(Point pointInElement) => Engine.Input(new ContentPress(InContent(pointInElement), 2));

        /// <summary>How far one notch of the wheel slides a box sideways, in the content's own units.</summary>
        private const double SlidePerNotch = 48;

        /// <summary>
        /// The wheel turned sideways over a point on this content, <paramref name="notches"/> notches towards the end of its lines — a touchpad's
        /// sweep being parts of one — taken by the engine as a slide of the box there. False where nothing there slides.
        /// </summary>
        private bool PointerSlid(Point pointInElement, double notches) =>
            Engine.Input(new ContentSlide(InContent(pointInElement), notches * SlidePerNotch));

        /// <summary>
        /// The wheel turned over this content: tilted or swept sideways — which Avalonia hands over as it is, tilted right being towards the end
        /// of the lines — or turned with Shift held, which turns it sideways as it does everywhere on Windows, turned up being back towards the
        /// start. Either is taken as a slide of the box under the pointer, where one slides.
        /// </summary>
        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            base.OnPointerWheelChanged(e);
            if (e.Handled) return;

            var at = e.GetPosition(this);
            if (e.Delta.X != 0 && PointerSlid(at, -e.Delta.X)) e.Handled = true;
            else if (e.Delta.Y != 0 && e.KeyModifiers == KeyModifiers.Shift && PointerSlid(at, -e.Delta.Y)) e.Handled = true;
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;

            Tip(null);
            if (e.ClickCount == 2)
            {
                PointerDoubleClick(e.GetPosition(this));
                return;
            }

            // Claimed only where the content took the press, so a press it made nothing of is left unhandled and uncaptured for whatever shows the
            // content — which is how a viewport knows it may pan from there. With the keys held as it was pressed: Ctrl adds what it lands on to
            // what is picked out, and Shift picks out to it.
            if (!BeginPointerSelect(e.GetPosition(this), e.KeyModifiers)) return;

            _pressing = e.Pointer;
            e.Pointer.Capture(this);
            e.Handled = true;
        }

        /// <summary>
        /// The capture taken away, by a host that has decided the gesture is its own after all. The press is over as far as this content goes: the
        /// release will be delivered to whoever holds the capture, so without this the drag would run on and every later move would extend a
        /// selection nobody started.
        /// </summary>
        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            base.OnPointerCaptureLost(e);
            LetGo();
        }

        /// <summary>The press let go of, where one is held.</summary>
        internal void LetGo()
        {
            if (_pressing is not null) EndPointerSelect();
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);

            // Where the pointer is, told the engine — which says what it shows, and what is drawn differently, only where that changes.
            var at = e.GetPosition(this);
            Engine.Input(new ContentHover(InContent(at)));

            if (_pressing is not null) ExtendPointerSelect(at);
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (e.InitialPressMouseButton != MouseButton.Left || _pressing is not { } pressing) return;

            // Released before the press is let go of, so the loss of the capture this causes finds nothing held.
            _pressing = null;
            pressing.Capture(null);
            Engine.Input(new ContentRelease());
        }

        protected override void OnPointerExited(PointerEventArgs e)
        {
            base.OnPointerExited(e);
            Tip(null);

            Engine.Input(new ContentHover(null));
        }

        // ── Layout and painting ─────────────────────────────────────────────────

        /// <summary>The width the content is laid in while what holds it slides sideways (<see cref="ContentEngine.SlidingRoom"/>).</summary>
        internal double? SlidingRoom
        {
            get => Engine.View.SlidingRoom;
            set => Engine.View.SlidingRoom = value;
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var room = Engine.View.RoomOffered(availableSize.Width, UnlimitedWidth);

            _measuring = true;
            try
            {
                Engine.View.Fit(room);
            }
            finally
            {
                _measuring = false;
            }

            // While something is being carried, what is on screen is what it would become, so that is what has to fit — otherwise the preview is
            // clipped at the settled content's width.
            var size = Engine.Frame.Preview?.Laid.Size ?? Laid.Size;
            var (wide, tall) = (Math.Ceiling(size.Width), Math.Ceiling(size.Height));

            // Content that scrolls itself is as large as its view, which it draws the part of the page under: as large as it is given.
            if (Engine.View.Scrolls)
                return new Size(double.IsPositiveInfinity(availableSize.Width) ? wide : availableSize.Width,
                                double.IsPositiveInfinity(availableSize.Height) ? tall : availableSize.Height);

            return new Size(wide, tall);
        }

        /// <summary>Content that scrolls itself tells the engine how large its view is, in the content's own units.</summary>
        protected override Size ArrangeOverride(Size finalSize)
        {
            if (Engine.View.Scrolls) Engine.View.Sized(finalSize.Width, finalSize.Height);

            // Never painted yet, the view may already stand off nought - a padding moves it: the first paint is anchored where it stands, here in
            // the layout pass rather than by the render pass, which only paints.
            if (Engine.View.Scrolls && _painted is null) Repaint();

            return finalSize;
        }

        public override void Render(DrawingContext dc)
        {
            // A transparent fill makes the whole element hit-testable, gaps between glyphs included — and, for content that scrolls itself, the
            // screen above and below it that is painted with it, which a slide can bring under the view before it is painted again.
            var (wide, tall) = (Bounds.Width, Bounds.Height);
            dc.FillRectangle(Brushes.Transparent, Engine.View.Scrolls ? new Rect(0, -tall, wide, tall * 3) : new Rect(0, 0, wide, tall));

            // Measured from where the paint was anchored when it was asked for (Repaint), and slid under the view from there: see ViewShift.
            var by = ViewShift;

            // Drawn as large as the view magnifies it, standing in as far as the view centres it: what is laid is never laid again for either.
            var (magnification, centred) = (Engine.View.Magnification, Engine.View.CentredBy);
            var placed = new Matrix(magnification, 0, 0, magnification, centred, 0);
            var device = placed * Matrix.CreateTranslation(_slid.X, _slid.Y) * Matrix.CreateScale(Scaling, Scaling);

            // What this paint draws from kept pictures is held until the next: what is drawn now is drawn from them again, and what is not is let go.
            var holding = new PaintedPictures();

            // Letters as the window draws them, which it hands down to everything in it.
            var letters = PaintedLetters.Inherited(this);
            using (dc.PushTransform(placed))
            {
                if (Engine.Frame.Preview is { } preview) PaintPreview(dc, preview.Laid, by, device, holding, letters);
                else PaintContent(dc, by, device, holding, letters);

                // Over everything, the buttons in the corner of the block the pointer is over.
                if (Engine.Frame.Corner is { } corner)
                    using (dc.PushOpacity(Engine.Frame.PointerOnCorner ? 1 : Faint))
                        AvaloniaPainter.Paint(dc, corner.Root, Palette.Text.Brush(), by: by, device: device, holding: holding, letters: letters);
            }
            _held = holding;
        }

        /// <summary>How many device pixels a device-independent pixel is drawn across where this is shown.</summary>
        private double Scaling => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;

        /// <summary>How thick the outline round what a carry would go into is drawn, and how far outside it.</summary>
        private const double MarkThickness = 2;

        /// <summary>The content, and everything drawn over it, measured from where the page is drawn from (<paramref name="by"/>).</summary>
        private void PaintContent(DrawingContext dc, LayoutVector by, Matrix device, PaintedPictures holding, TextOptions letters)
        {
            var laid = Laid;
            var state = State;

            // Only what is near the part on screen, where something says which part that is — in the content's own units, which is what the tree
            // is measured in.
            var shown = Engine.View.OnScreen;

            _painted = shown is { } near ? AvaloniaPainter.Around(near) : null;
            AvaloniaPainter.Paint(dc, laid.Root, Palette.Text.Brush(), shown, by, device, holding, letters);

            // One shape for the whole selection, joined across the spacing between what it holds — and not one box around it all: a column of a
            // matrix washed from its first cell to its last would highlight the lot. Only what is near the screen of it: a selection running down
            // a long document is washed where it can be seen.
            if (state.HasSelection && laid.Root.Wash(state.Selection, WashPad, _painted, by) is AvaloniaShape washed) dc.DrawGeometry(_wash, null, washed.Geometry);

            // What of content a binding supplied is picked out stands for no source, so it is washed piece by piece — over the shape it stands in
            // where it has one, as a range of source is. A box is right for a box, and wrong for an arrow: the box round a diagonal one is mostly
            // not the arrow.
            foreach (var picked in Engine.Frame.PickedWhole)
            {
                if (picked.OnPage(by) is AvaloniaShape standing) dc.DrawGeometry(_wash, null, standing.Geometry);
                else if (picked.Ink() is { IsEmpty: false } ink) dc.FillRectangle(_wash, LayoutRect.Inflate(LayoutRect.Offset(ink, by), WashPad, WashPad).ToAvalonia());
            }

            Waves(dc, by);

            PaintMarks(dc, laid, state, by);

            // What a carry would go into, outlined on the content as it stands: the drop is chosen against what is on screen.
            if (Engine.Frame.Marking is { } marked)
                dc.DrawRectangle(null, new ImmutablePen(Immutable(Palette.Accent.Brush()), MarkThickness),
                                 LayoutRect.Inflate(LayoutRect.Offset(marked, by), MarkThickness, MarkThickness).ToAvalonia());

            if (!Engine.Frame.ShowsCaret || !_caretVisible) return;

            // Where the engine says the carets stand: where something carried would land, and a caret on every line of a block of columns.
            foreach (var caret in Engine.Frame.CaretsShown()) DrawCaret(dc, caret.X + by.X, caret.Y + by.Y, caret.Height);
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
                Repaint();
            }
        }

        private bool _highlightsCaretLine;

        /// <summary>
        /// The marks laid over the view of the document (<see cref="ContentEditor.Marks"/>), each drawn as it says in the ink its token is in the
        /// theme — asked only about the stretch near the screen (<see cref="ContentEngine.MarksNear"/>) — and, first, the line the caret is on
        /// where that is washed.
        /// </summary>
        private void PaintMarks(DrawingContext dc, Laid laid, EditState state, LayoutVector by)
        {
            if (Engine.Frame.NearScreen(_painted) is not { } near) return;

            var caretLine = HighlightsCaretLine && !state.HasSelection;
            var marks = Engine.Frame.MarksNear(near);
            if ((marks is null || marks.Count == 0) && !caretLine) return;

            // A wash across the page runs from its left edge on screen to past the end of its longest line, however far it has slid.
            var width = Math.Max(Bounds.Width, laid.Size.Width + by.X);
            var inks = new Dictionary<string, IBrush>(StringComparer.Ordinal);

            if (caretLine)
                foreach (var (top, tall) in Engine.Frame.RowsOfLines(state.Caret, state.Caret, near))
                    dc.FillRectangle(Ink(inks, CaretLineToken, Palette.TextMuted), new Rect(0, top + by.Y, width, tall));

            if (marks is null || marks.Count == 0) return;

            IPen? hairline = null;

            foreach (var mark in marks)
            {
                switch (mark.Kind)
                {
                    case ContentMarkKind.Wash:
                        foreach (var run in LayoutQuery.Clusters(laid.Root.RangeRects(mark.Start, mark.Length), 0))
                            dc.FillRectangle(Ink(inks, mark.Token, Palette.Marked), LayoutRect.Offset(run, by).ToAvalonia());
                        break;

                    case ContentMarkKind.Outline:
                        var pen = new ImmutablePen(Immutable(Ink(inks, mark.Token, Palette.Accent)), Math.Max(1, Palette.TextSize / 13.5));
                        foreach (var run in LayoutQuery.Clusters(laid.Root.RangeRects(mark.Start, mark.Length), 0))
                            dc.DrawRectangle(null, pen, LayoutRect.Offset(run, by).ToAvalonia());
                        break;

                    case ContentMarkKind.Underbar:
                        if ((mark.Colour is { } colour ? Colour(colour) : Named(inks, mark.Token)) is not { } bar) break;

                        // Edged by a hairline, so a white or nearly clear colour is still a mark rather than nothing.
                        hairline ??= new ImmutablePen(Immutable(Ink(inks, "BorderBrush", Palette.TextMuted)), 0.6);
                        var thick = Math.Max(2, Palette.TextSize / 6.75);
                        foreach (var run in laid.Root.RangeRects(mark.Start, mark.Length))
                            dc.DrawRectangle(bar, hairline, new Rect(run.X + by.X, run.Y + by.Y + run.Height - thick, run.Width, thick));
                        break;

                    case ContentMarkKind.LineWash or ContentMarkKind.Veil:
                        var ground = Ink(inks, mark.Token, Palette.TextMuted);
                        foreach (var (top, tall) in Engine.Frame.RowsOfLines(mark.Start, mark.End, near))
                            dc.FillRectangle(ground, new Rect(0, top + by.Y, width, tall));
                        break;
                }
            }
        }

        /// <summary>The brush <paramref name="token"/> names in the theme — <paramref name="fallback"/> where it names none — found once a paint.</summary>
        private IBrush Ink(Dictionary<string, IBrush> found, string token, LayoutInk fallback)
        {
            if (found.TryGetValue(token, out var known)) return known;

            return found[token] = this.TryFindResource(token, ActualThemeVariant, out var value) && value is IBrush brush ? brush : fallback.Brush();
        }

        /// <summary>A colour the document names, as a brush.</summary>
        private static IBrush Colour(uint argb) =>
            new ImmutableSolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));

        /// <summary>What the theme names <paramref name="token"/> — a brush, or a colour — or null where it names nothing so.</summary>
        private IBrush? Named(Dictionary<string, IBrush> found, string token)
        {
            if (found.TryGetValue(token, out var known)) return known;

            var named = this.TryFindResource(token, ActualThemeVariant, out var value) ? value switch
            {
                IBrush brush => brush,
                Color colour => Colour((uint)((colour.A << 24) | (colour.R << 16) | (colour.G << 8) | colour.B)),
                _ => null,
            } : null;

            if (named is not null) found[token] = named;
            return named;
        }

        private static IImmutableBrush Immutable(IBrush brush) => brush as IImmutableBrush ?? brush.ToImmutable();

        /// <summary>
        /// A wave under whatever could not be read, drawn over the content rather than instead of it: the parts that did read are still worth
        /// looking at, and the reader needs to see which part is not. Only the waves the engine says are near what is painted
        /// (<see cref="ContentEngine.WavesNear"/>), each measured from where the page is drawn from (<paramref name="by"/>).
        /// </summary>
        private void Waves(DrawingContext dc, LayoutVector by)
        {
            foreach (var wave in Engine.Frame.WavesNear(_painted))
                dc.DrawGeometry(null, wave.Severity == LayoutSeverity.Error ? ErrorWave : WarningWave,
                                Squiggle.Under(wave.Runs.Select(run => LayoutRect.Offset(run, by).ToAvalonia())));
        }

        /// <summary>What a wave is drawn with, in the colour of what it is under.</summary>
        private IPen ErrorWave => _errorPen ??= new ImmutablePen(Immutable(Palette.Danger.Brush()), 1.0);

        private IPen WarningWave => _warningPen ??= new ImmutablePen(Immutable(Palette.Warning.Brush()), 1.0);

        private IPen? _errorPen;
        private IPen? _warningPen;

        /// <summary>
        /// The part of the element on screen, in its own coordinates — what whatever scrolls it says it is showing — or null where all of it may
        /// be looked at. Only the blocks near it are painted, and the pictures kept of blocks far from it are let go, so a document costs about a
        /// screen of pictures however long it is.
        /// </summary>
        public Rect? OnScreen
        {
            get => _onScreen;
            set
            {
                if (_onScreen == value) return;
                _onScreen = value;

                Engine.View.OnScreen = value is { } seen ? new LayoutRect(seen.X, seen.Y, seen.Width, seen.Height) : null;

                // Painted again only once what is shown leaves what was painted round it last time.
                if (value is not { } shown || _painted is not { } painted || !painted.Contains(new LayoutRect(shown.X, shown.Y, shown.Width, shown.Height)))
                    Repaint();
            }
        }

        private Rect? _onScreen;

        /// <summary>What was painted round what was shown, the last time anything was painted — in the content's own units.</summary>
        private LayoutRect? _painted;

        /// <summary>The kept pictures the last paint drew, held while it stands.</summary>
        private PaintedPictures? _held;

        /// <summary>
        /// Draws the content as it would read after the drop, with the carried part in the accent colour — once it's merged in (braces, spacing
        /// and all) nothing else would distinguish it.
        /// </summary>
        private void PaintPreview(DrawingContext dc, Laid preview, LayoutVector by, Matrix device, PaintedPictures holding, TextOptions letters)
        {
            AvaloniaPainter.Paint(dc, preview.Root, Palette.Text.Brush(), by: by, device: device, holding: holding, letters: letters);

            // Over the top rather than instead of: painting all of it and then the carried part again is what keeps this to two calls, and the
            // second colour is the one that shows.
            foreach (var piece in Engine.Frame.PiecesCarried())
                AvaloniaPainter.PaintOne(dc, piece, Palette.Accent.Brush(), by, device, holding, letters);
        }

        /// <summary>The caret itself. One place, so content that is empty draws the same one as any other.</summary>
        private void DrawCaret(DrawingContext dc, double x, double y, double height) =>
            dc.DrawLine(CaretPen, new Point(x, y), new Point(x, y + Math.Max(height, 1)));

        /// <summary>What the caret is drawn with, in the accent.</summary>
        private IPen CaretPen => _caretPen ??= new ImmutablePen(Immutable(Palette.Accent.Brush()), 1.4);

        private IPen? _caretPen;

        /// <summary>A point in the element's own pixels, read as a point in the content's — on the page, where the view stands over part of it.</summary>
        internal LayoutPoint InContent(Point point)
        {
            var (by, magnification) = (ViewShift, Engine.View.Magnification);
            return new LayoutPoint(((point.X - Engine.View.CentredBy) / magnification) - by.X, (point.Y / magnification) - by.Y);
        }

        /// <summary>The mini ribbon a right-click opens where the pointer is, as the engine builds it (<see cref="ContentEngine.RibbonAt"/>) — drawn here, and nothing more.</summary>
        public Control? BuildRibbon(Point? at = null) =>
            at is { } pointer && Engine.RibbonAt(InContent(pointer)) is { } ribbon ? new DiagramRibbon(ribbon.Controls, ribbon.Use) : null;
    }
}
