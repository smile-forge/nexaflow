using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Nexaflow.Terminal;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Visuals.Avalonia.Terminal;

/// <summary>
/// A terminal, drawn: the <see cref="Display"/> a page hands it — scrollback above, the screen below, the cursor among them — cell by
/// cell in the theme's colours, with a scroll bar beside it, and what the person does in it sent to the page's <see cref="Input"/>.
/// <para>
/// <strong>Drawn, not built.</strong> No control stands for a line. Each <see cref="TerminalLine"/> is shaped once into glyph runs
/// (<see cref="TerminalShaper"/>) and kept for as long as it is the same line — a line the shell has not touched stays the same object —
/// and only the lines in view are drawn, so a screen of output costs the lines that changed, however long the scrollback. The display
/// catches up once per turn of the UI thread, so a flood of output is a frame, not one per chunk.
/// </para>
/// <para>
/// <strong>Following.</strong> While the view stands at the bottom it follows the output down; scrolled back, it stays on what it shows,
/// by line number, as lines arrive and the oldest go. Typing brings it back.
/// </para>
/// <para>
/// <strong>Its size is the shell's.</strong> How many cells fit is worked out from the font and told to <see cref="Input"/> once a resize
/// has settled, since a shell redraws for every size it is told.
/// </para>
/// </summary>
public sealed partial class NexaTerminalSurface : Control
{
    public static readonly StyledProperty<TerminalDisplay?> DisplayProperty =
        AvaloniaProperty.Register<NexaTerminalSurface, TerminalDisplay?>(nameof(Display));

    public static readonly StyledProperty<ITerminalInput?> InputProperty =
        AvaloniaProperty.Register<NexaTerminalSurface, ITerminalInput?>(nameof(Input));

    public static readonly StyledProperty<FontFamily> FontFamilyProperty =
        AvaloniaProperty.Register<NexaTerminalSurface, FontFamily>(nameof(FontFamily), new FontFamily("Consolas, Cascadia Mono, Courier New"));

    public static readonly StyledProperty<double> FontSizeProperty =
        AvaloniaProperty.Register<NexaTerminalSurface, double>(nameof(FontSize), 12);

    public static readonly StyledProperty<Thickness> PaddingProperty =
        AvaloniaProperty.Register<NexaTerminalSurface, Thickness>(nameof(Padding), new Thickness(14, 10));

    /// <summary>How long a resize must rest before the shell is told the new size.</summary>
    private static readonly TimeSpan ResizeSettle = TimeSpan.FromMilliseconds(120);

    /// <summary>How long the cursor is shown, and hidden, while it blinks.</summary>
    private static readonly TimeSpan BlinkHalf = TimeSpan.FromMilliseconds(530);

    private readonly ScrollBar _bar = new()
    {
        Orientation         = Orientation.Vertical,
        AllowAutoHide       = false,
        HorizontalAlignment = HorizontalAlignment.Right,
    };

    private readonly DispatcherTimer _settle;
    private readonly DispatcherTimer _blink;

    private TerminalDisplay? _shown;
    private TerminalShaper? _shaper;
    private TerminalInks? _inks;
    private Dictionary<TerminalLine, ShapedTerminalLine> _shaped = new(ReferenceEqualityComparer.Instance);

    // The area the cells are drawn in, and how many fit there.
    private Rect _area;
    private int _rows;
    private int _columns;

    // The size the input was last told, so a settled size is told once.
    private (int Columns, int Rows) _told;

    // The number of the line at the top of the view, and whether the view follows the output down.
    private long _topLine;
    private bool _following = true;

    // The bar is being set from here, so its value changing is no scroll of the person's.
    private bool _settingBar;

    private bool _caretShown = true;

    static NexaTerminalSurface()
    {
        FocusableProperty.OverrideDefaultValue<NexaTerminalSurface>(true);
        ClipToBoundsProperty.OverrideDefaultValue<NexaTerminalSurface>(true);
        AffectsMeasure<NexaTerminalSurface>(PaddingProperty);
    }

    public NexaTerminalSurface()
    {
        VisualChildren.Add(_bar);
        LogicalChildren.Add(_bar);
        _bar.ValueChanged += (_, _) => { if (!_settingBar) ScrollTo((int)Math.Round(_bar.Value)); };

        _settle = new DispatcherTimer(ResizeSettle, DispatcherPriority.Background, (_, _) => TellSize());
        _blink  = new DispatcherTimer(BlinkHalf, DispatcherPriority.Background, (_, _) => Blink());

        ResourcesChanged          += (_, _) => Restyle();
        ActualThemeVariantChanged += (_, _) => Restyle();
        ContextMenu = BuildMenu();
        AddInputHandlers();
    }

    /// <summary>What is shown: the scrollback, the screen and the cursor.</summary>
    public TerminalDisplay? Display
    {
        get => GetValue(DisplayProperty);
        set => SetValue(DisplayProperty, value);
    }

    /// <summary>Where what the person types, pastes and resizes goes.</summary>
    public ITerminalInput? Input
    {
        get => GetValue(InputProperty);
        set => SetValue(InputProperty, value);
    }

    /// <summary>The family the cells are set in — a monospaced one; a character it lacks is set in a face the system finds.</summary>
    public FontFamily FontFamily
    {
        get => GetValue(FontFamilyProperty);
        set => SetValue(FontFamilyProperty, value);
    }

    /// <summary>The size the cells are set at.</summary>
    public double FontSize
    {
        get => GetValue(FontSizeProperty);
        set => SetValue(FontSizeProperty, value);
    }

    /// <summary>The space between the edge and the cells.</summary>
    public Thickness Padding
    {
        get => GetValue(PaddingProperty);
        set => SetValue(PaddingProperty, value);
    }

    /// <summary>How many columns and rows of cells fit the view now.</summary>
    public (int Columns, int Rows) Cells => (_columns, _rows);

    /// <summary>The width of a cell and the height of a line, in the font now set.</summary>
    internal (double Width, double Height) CellSize => Shaper is { } shaper ? (shaper.CellWidth, shaper.LineHeight) : (0, 0);

    /// <summary>Whether the view follows the output down.</summary>
    public bool IsFollowing => _following;

    /// <summary>The index of the line at the top of the view.</summary>
    public int FirstShownLine => _shown is { } display ? TopIndex(display) : 0;

    /// <summary>Where the cursor is drawn, in the surface's own coordinates; null while it is scrolled out of view or nothing is shown — what a
    /// page anchors something it shows at the cursor to, such as suggestions for what is being typed.</summary>
    public Rect? CursorBounds
        => _shown is { } display && Shaper is { } shaper && display.CursorLine - TopIndex(display) is var row && row >= 0 && row < _rows
            ? CellBox(row, display.CursorColumn, shaper)
            : null;

    /// <summary>Lines shaped and kept for drawing, for a test to see unchanged lines reused rather than shaped again.</summary>
    internal int ShapedLines => _shaped.Count;

    private TerminalShaper? Shaper
    {
        get
        {
            if (_shaper is { } shaper && shaper.Size == FontSize && shaper.Family == FontFamily) return shaper;
            ForgetShapes();
            return _shaper = new TerminalShaper(FontFamily, Math.Max(1, FontSize));
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == DisplayProperty)
        {
            if (_shown is { } old) old.Changed -= OnDisplayChanged;
            _shown = change.GetNewValue<TerminalDisplay?>();
            if (_shown is { } now) now.Changed += OnDisplayChanged;
            _following = true;
            _selection = null;
            ForgetShapes();
            FollowOutput();
        }
        else if (change.Property == FontFamilyProperty || change.Property == FontSizeProperty)
        {
            InvalidateArrange();
            InvalidateVisual();
        }
        else if (change.Property == IsFocusedProperty || change.Property == IsKeyboardFocusWithinProperty)
        {
            Caret(restart: true);
        }
        else if (change.Property == InputProperty)
        {
            _told = default;
            if (_columns > 0 && _rows > 0) TellSize();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Restyle();
        MotionPolicy.Changed += OnMotionChanged;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        MotionPolicy.Changed -= OnMotionChanged;
        _settle.Stop();
        _blink.Stop();
        ForgetShapes();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new NexaTerminalSurfaceAutomationPeer(this);

    // ── Layout ────────────────────────────────────────────────────────────

    protected override Size MeasureOverride(Size availableSize)
    {
        _bar.Measure(availableSize);
        double width  = double.IsInfinity(availableSize.Width) ? 640 : availableSize.Width;
        double height = double.IsInfinity(availableSize.Height) ? 400 : availableSize.Height;
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double barWidth = _bar.DesiredSize.Width;
        _bar.Arrange(new Rect(finalSize.Width - barWidth, 0, barWidth, finalSize.Height));

        var padding = Padding;
        _area = new Rect(padding.Left, padding.Top,
                         Math.Max(0, finalSize.Width - barWidth - padding.Left - padding.Right),
                         Math.Max(0, finalSize.Height - padding.Top - padding.Bottom));

        if (Shaper is { } shaper && shaper.CellWidth > 0 && shaper.LineHeight > 0)
        {
            int columns = (int)(_area.Width / shaper.CellWidth);
            int rows    = (int)(_area.Height / shaper.LineHeight);
            if (columns > 0 && rows > 0 && (columns, rows) != (_columns, _rows))
            {
                bool first = _columns == 0;
                (_columns, _rows) = (columns, rows);
                if (first) TellSize();
                else       { _settle.Stop(); _settle.Start(); }
                FollowOutput();
            }
        }
        return finalSize;
    }

    /// <summary>Tells the input the size the view has settled on, once.</summary>
    private void TellSize()
    {
        _settle.Stop();
        if (_columns <= 0 || _rows <= 0 || Input is not { } input || _told == (_columns, _rows)) return;
        _told = (_columns, _rows);
        input.Resize(_columns, _rows);
    }

    // ── Following the display ─────────────────────────────────────────────

    private void OnDisplayChanged(object? sender, TerminalDisplayChange change)
    {
        if (_following) FollowOutput();
        else
        {
            if (_shown is { } display && _topLine < display.FirstLineNumber) _topLine = display.FirstLineNumber;
            UpdateBar();
        }
        InvalidateVisual();
        _ime?.Moved();
        _peer?.TextChangedNow();
    }

    /// <summary>The index of the line at the top of the view, kept where a full view ends at the last line.</summary>
    private int TopIndex(TerminalDisplay display)
        => (int)Math.Clamp(_topLine - display.FirstLineNumber, 0, Math.Max(0, display.LineCount - Math.Max(1, _rows)));

    /// <summary>Puts the view at the bottom and follows the output down from there.</summary>
    private void FollowOutput()
    {
        _following = true;
        if (_shown is { } display) _topLine = display.FirstLineNumber + Math.Max(0, display.LineCount - Math.Max(1, _rows));
        UpdateBar();
        InvalidateVisual();
    }

    /// <summary>Puts line <paramref name="index"/> at the top of the view — following the output when that is as low as it goes.</summary>
    internal void ScrollTo(int index)
    {
        if (_shown is not { } display) return;
        int bottom = Math.Max(0, display.LineCount - Math.Max(1, _rows));
        index = Math.Clamp(index, 0, bottom);
        _topLine   = display.FirstLineNumber + index;
        _following = index >= bottom;
        UpdateBar();
        InvalidateVisual();
        _ime?.Moved();
    }

    /// <summary>Moves the view <paramref name="lines"/> lines down (up, when negative).</summary>
    internal void ScrollBy(int lines)
    {
        if (_shown is { } display) ScrollTo(TopIndex(display) + lines);
    }

    private void UpdateBar()
    {
        _settingBar = true;
        try
        {
            if (_shown is not { } display)
            {
                _bar.Maximum = 0;
                _bar.Value   = 0;
                return;
            }
            int rows = Math.Max(1, _rows);
            _bar.Maximum      = Math.Max(0, display.LineCount - rows);
            _bar.ViewportSize = rows;
            _bar.LargeChange  = rows;
            _bar.SmallChange  = 1;
            _bar.Value        = TopIndex(display);
            // Always there, so the width the shell is told never changes as output first scrolls; idle while there is nothing above.
            _bar.IsEnabled    = _bar.Maximum > 0;
        }
        finally { _settingBar = false; }
    }

    // ── Theme ─────────────────────────────────────────────────────────────

    /// <summary>Reads the theme's colours again, and draws with them.</summary>
    private void Restyle()
    {
        if (TopLevel.GetTopLevel(this) is null) return;
        _inks = TerminalInks.Read(this, ActualThemeVariant);
        ForgetShapes();
        InvalidateVisual();
    }

    private void ForgetShapes()
    {
        foreach (var shaped in _shaped.Values) shaped.Dispose();
        _shaped = new Dictionary<TerminalLine, ShapedTerminalLine>(ReferenceEqualityComparer.Instance);
    }

    // ── Drawing ───────────────────────────────────────────────────────────

    public override void Render(DrawingContext context)
    {
        // Transparent, not nothing: the whole surface takes the pointer.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (_shown is not { } display || Shaper is not { } shaper || _inks is not { } inks || _rows <= 0) return;

        var drawn = new Dictionary<TerminalLine, ShapedTerminalLine>(ReferenceEqualityComparer.Instance);
        int top   = TopIndex(display);
        int end   = Math.Min(display.LineCount, top + _rows + 1);
        var picked = _selection is { } selection && !selection.IsEmpty(display) ? selection.Span(display) : ((TerminalPoint, TerminalPoint)?)null;

        using (context.PushClip(_area))
        {
            for (int index = top; index < end; index++)
            {
                var line = display.LineAt(index);
                if (!drawn.TryGetValue(line, out var shaped))
                {
                    if (!_shaped.Remove(line, out shaped)) shaped = shaper.Shape(line, inks);
                    drawn[line] = shaped;
                }

                double y = _area.Top + ((index - top) * shaper.LineHeight);
                using (context.PushTransform(Matrix.CreateTranslation(_area.Left, y)))
                {
                    foreach (var (box, brush) in shaped.Backgrounds) context.FillRectangle(brush, box);
                    if (picked is { } span) Highlight(context, span, display.FirstLineNumber + index, shaper, inks);
                    foreach (var (run, brush) in shaped.Glyphs) context.DrawGlyphRun(brush, run);
                    foreach (var (from, to, brush) in shaped.Strokes) context.DrawLine(new Pen(brush, shaper.StrokeWidth), from, to);
                }
            }

            DrawCursor(context, display, top, shaper, inks);
            DrawComposition(context, display, top, shaper, inks);
        }

        // What was drawn last time and is out of view now is let go.
        foreach (var gone in _shaped.Values) gone.Dispose();
        _shaped = drawn;
    }

    /// <summary>Washes the part of line <paramref name="number"/> that is picked out.</summary>
    private void Highlight(DrawingContext context, (TerminalPoint Start, TerminalPoint End) span, long number, TerminalShaper shaper,
                           TerminalInks inks)
    {
        if (number < span.Start.Line || number > span.End.Line) return;
        double from = number == span.Start.Line ? span.Start.Column * shaper.CellWidth : 0;
        double to   = number == span.End.Line ? Math.Min(span.End.Column, _columns + 1) * shaper.CellWidth : _area.Width;
        if (to > from) context.FillRectangle(inks.Selection, new Rect(from, 0, to - from, shaper.LineHeight));
    }

    /// <summary>
    /// The cursor where the program left it, when it shows it: a block with its cell's character drawn over it in the page's colour while
    /// the surface has the keyboard — blinking, where the system lets things move — and an outline while it does not.
    /// </summary>
    private void DrawCursor(DrawingContext context, TerminalDisplay display, int top, TerminalShaper shaper, TerminalInks inks)
    {
        if (!display.CursorVisible || !_caretShown || _composition is { Length: > 0 }) return;
        int row = display.CursorLine - top;
        if (row < 0 || row >= _rows) return;

        var cell = CellBox(row, display.CursorColumn, shaper);
        if (!IsKeyboardFocusWithin)
        {
            context.DrawRectangle(null, new Pen(inks.Cursor, 1), cell.Deflate(0.5));
            return;
        }

        context.FillRectangle(inks.Cursor, cell);
        var line = display.LineAt(display.CursorLine);
        if (display.CursorColumn < line.Text.Length && shaper.Cell(line.Text[display.CursorColumn], line.StyleAt(display.CursorColumn)) is { } glyph)
        {
            using (context.PushTransform(Matrix.CreateTranslation(cell.X, cell.Y))) context.DrawGlyphRun(inks.Page, glyph);
            glyph.Dispose();
        }
    }

    /// <summary>The cell at view row <paramref name="row"/>, column <paramref name="column"/>, in the surface's space.</summary>
    private Rect CellBox(int row, int column, TerminalShaper shaper)
        => new(_area.Left + (column * shaper.CellWidth), _area.Top + (row * shaper.LineHeight), shaper.CellWidth, shaper.LineHeight);

    // ── The cursor's blink ────────────────────────────────────────────────

    private void OnMotionChanged(object? sender, EventArgs e) => Caret(restart: true);

    /// <summary>Shows the cursor now, and blinks it from here while the surface has the keyboard and the system lets things move.</summary>
    private void Caret(bool restart)
    {
        _caretShown = true;
        _blink.Stop();
        if (restart && IsKeyboardFocusWithin && MotionPolicy.Enabled) _blink.Start();
        InvalidateVisual();
    }

    private void Blink()
    {
        _caretShown = !_caretShown;
        InvalidateVisual();
    }
}
