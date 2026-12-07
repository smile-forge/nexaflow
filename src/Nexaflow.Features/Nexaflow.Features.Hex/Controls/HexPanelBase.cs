using System.Globalization;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Nexaflow.Features.Hex.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Features.Hex.Controls;

/// <summary>
/// What the hex and decoded panes share: they draw the <see cref="HexViewModel"/> they are given as their data context, a row of sixteen
/// bytes a line from its top row down, in one monospace face; the cell metrics that face gives at <see cref="TextSize"/>; the theme's
/// brushes, set from the markup as dynamic resources so a theme change repaints them; and the pointer, wheel and keyboard gestures that
/// are the same in both — a press puts the cursor on a byte and a drag selects, the wheel scrolls by rows, the arrows walk the bytes.
/// Both are fixed grids drawn cell by cell, so a change of text size is a change to the whole layout: the column positions, the row height
/// and the rows the page scrolls by all fall out of one measurement, and the two panes never disagree about it.
/// <para>
/// Only the rows in sight are drawn — what the buffer is asked for is one row's bytes per row, whatever the file's size.
/// </para>
/// </summary>
public abstract class HexPanelBase : Control
{
    /// <summary>Point size the grid is drawn at. <c>NaN</c> follows the shell's <see cref="TextTypography.BaseFontSize"/>.</summary>
    public static readonly StyledProperty<double> TextSizeProperty =
        AvaloniaProperty.Register<HexPanelBase, double>(nameof(TextSize), double.NaN);

    /// <summary>The pane's fill.</summary>
    public static readonly StyledProperty<IBrush?> BackgroundProperty =
        AvaloniaProperty.Register<HexPanelBase, IBrush?>(nameof(Background));

    /// <summary>A byte as read.</summary>
    public static readonly StyledProperty<IBrush?> TextBrushProperty =
        AvaloniaProperty.Register<HexPanelBase, IBrush?>(nameof(TextBrush));

    /// <summary>What is there but says little: the address column, a zero byte, a byte the encoding cannot show.</summary>
    public static readonly StyledProperty<IBrush?> MutedBrushProperty =
        AvaloniaProperty.Register<HexPanelBase, IBrush?>(nameof(MutedBrush));

    /// <summary>The cursor's outline; the selection is this at a fraction of its strength.</summary>
    public static readonly StyledProperty<IBrush?> AccentBrushProperty =
        AvaloniaProperty.Register<HexPanelBase, IBrush?>(nameof(AccentBrush));

    /// <summary>A byte changed since the file was opened or saved — what makes an uncommitted edit stand out from the original.</summary>
    public static readonly StyledProperty<IBrush?> EditedBrushProperty =
        AvaloniaProperty.Register<HexPanelBase, IBrush?>(nameof(EditedBrush));

    /// <summary>The rule between the hex columns and what follows them.</summary>
    public static readonly StyledProperty<IBrush?> RuleBrushProperty =
        AvaloniaProperty.Register<HexPanelBase, IBrush?>(nameof(RuleBrush));

    /// <summary>How strongly the accent fills a selected byte, out of 255.</summary>
    private const byte SelectionAlpha = 60;

    /// <summary>The rows one notch of the wheel scrolls.</summary>
    private const double RowsPerNotch = 3;

    private static readonly Typeface Face = new("Cascadia Mono, Consolas, Courier New");

    private bool _metricsReady;
    private IBrush? _selectionBrush;
    private IPen? _cursorPen, _rulePen;
    private double _wheelRows;

    static HexPanelBase()
    {
        FocusableProperty.OverrideDefaultValue<HexPanelBase>(true);
        ClipToBoundsProperty.OverrideDefaultValue<HexPanelBase>(true);
        AffectsRender<HexPanelBase>(BackgroundProperty, TextBrushProperty, MutedBrushProperty, AccentBrushProperty,
                                    EditedBrushProperty, RuleBrushProperty);
    }

    protected HexPanelBase()
    {
        Cursor = new Cursor(StandardCursorType.Ibeam);
    }

    public double TextSize
    {
        get => GetValue(TextSizeProperty);
        set => SetValue(TextSizeProperty, value);
    }

    public IBrush? Background
    {
        get => GetValue(BackgroundProperty);
        set => SetValue(BackgroundProperty, value);
    }

    public IBrush? TextBrush
    {
        get => GetValue(TextBrushProperty);
        set => SetValue(TextBrushProperty, value);
    }

    public IBrush? MutedBrush
    {
        get => GetValue(MutedBrushProperty);
        set => SetValue(MutedBrushProperty, value);
    }

    public IBrush? AccentBrush
    {
        get => GetValue(AccentBrushProperty);
        set => SetValue(AccentBrushProperty, value);
    }

    public IBrush? EditedBrush
    {
        get => GetValue(EditedBrushProperty);
        set => SetValue(EditedBrushProperty, value);
    }

    public IBrush? RuleBrush
    {
        get => GetValue(RuleBrushProperty);
        set => SetValue(RuleBrushProperty, value);
    }

    /// <summary>The page drawn — this pane's data context.</summary>
    protected HexViewModel? Page { get; private set; }

    /// <summary>Width of one character cell.</summary>
    protected double CharW { get; private set; } = 8;

    /// <summary>Height of one row.</summary>
    protected double RowH { get; private set; } = 18;

    /// <summary>Size in effect — an explicit <see cref="TextSize"/>, else the shell's text size.</summary>
    private double EffectiveTextSize => double.IsNaN(TextSize) ? TextTypography.BaseFontSize : TextSize;

    /// <summary>Rows that fit at the current height. At least one, so an empty viewport still renders.</summary>
    public int VisibleRowCount
    {
        get
        {
            EnsureMetrics();
            return Bounds.Height > 0 ? Math.Max(1, (int)(Bounds.Height / RowH)) : 1;
        }
    }

    /// <summary>
    /// Whether this pane tells the page how many rows are in sight — what the page scrolls and pages by. One pane does: the two stand
    /// side by side at one height, and the decoded one may be hidden.
    /// </summary>
    protected virtual bool SetsRowsInSight => false;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (Page is not null) Page.InvalidateView -= InvalidateVisual;
        Page = DataContext as HexViewModel;
        if (Page is not null) Page.InvalidateView += InvalidateVisual;
        PublishRowsInSight();
        InvalidateVisual();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        PublishRowsInSight();
    }

    /// <summary>Tells the page how many rows now fit, if this is the pane that says and the count has changed. Never from a paint: the
    /// page repaints on the change, and a visual invalidated while the frame is being drawn is a fault.</summary>
    private void PublishRowsInSight()
    {
        if (!SetsRowsInSight || Page is not { } page || Bounds.Height <= 0) return;
        int count = VisibleRowCount;
        if (page.VisibleRowCount != count) page.VisibleRowCount = count;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == TextSizeProperty)
        {
            _metricsReady = false;
            InvalidateMeasure();
            PublishRowsInSight();
            InvalidateVisual();
        }
        else if (change.Property == AccentBrushProperty)
        {
            _selectionBrush = null;
            _cursorPen      = null;
        }
        else if (change.Property == RuleBrushProperty)
        {
            _rulePen = null;
        }
    }

    // ── Metrics ───────────────────────────────────────────────────────────────

    /// <summary>Measures the cell once per size change. Cheap to call on every render.</summary>
    protected void EnsureMetrics()
    {
        if (_metricsReady) return;
        var probe = MakeText("M", Brushes.White);
        CharW = probe.WidthIncludingTrailingWhitespace;
        RowH  = Math.Max(Math.Ceiling(probe.Height) + 4, 18);
        _metricsReady = true;
        OnMetricsChanged();
    }

    /// <summary>Hook for a pane that caches anything derived from the cell size (column positions).</summary>
    protected virtual void OnMetricsChanged() { }

    /// <summary>The width the pane wants for its sixteen columns at the current cell size.</summary>
    protected abstract double ContentWidth { get; }

    protected override Size MeasureOverride(Size availableSize)
    {
        EnsureMetrics();
        return new Size(double.IsInfinity(availableSize.Width)  ? ContentWidth : 0,
                        double.IsInfinity(availableSize.Height) ? RowH * 10   : 0);
    }

    protected FormattedText MakeText(string text, IBrush brush)
        => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, EffectiveTextSize, brush);

    // ── Paint ─────────────────────────────────────────────────────────────────

    protected IBrush SelectionBrush => _selectionBrush ??= AccentBrush is ISolidColorBrush accent
        ? new ImmutableSolidColorBrush(Color.FromArgb(SelectionAlpha, accent.Color.R, accent.Color.G, accent.Color.B))
        : Brushes.Transparent;

    protected IPen? CursorPen => _cursorPen ??= AccentBrush is { } accent ? new ImmutablePen(accent.ToImmutable(), 1.5) : null;

    protected IPen? RulePen => _rulePen ??= RuleBrush is { } rule ? new ImmutablePen(rule.ToImmutable(), 1) : null;

    protected IBrush Ink   => TextBrush  ?? Brushes.Gray;
    protected IBrush Muted => MutedBrush ?? Ink;

    /// <summary>Fills the pane and, with a page to draw and room to draw it in, paints each row in sight.</summary>
    public sealed override void Render(DrawingContext context)
    {
        // A fill, even a clear one, is what makes the whole pane take a press.
        context.FillRectangle(Background ?? Brushes.Transparent, new Rect(Bounds.Size));
        if (Page is not { } page || Bounds.Width <= 0 || Bounds.Height <= 0) return;

        EnsureMetrics();
        RenderFrame(context, page);

        int  rows   = VisibleRowCount;
        long total  = page.TotalRows;
        long length = page.Buffer.VirtualLength;
        for (int r = 0; r < rows; r++)
        {
            long row = page.TopRow + r;
            if (row >= total) break;
            long rowOffset = row * 16;
            int  count     = (int)Math.Min(16, length - rowOffset);
            if (count <= 0) break;

            RenderRow(context, page, rowOffset, page.Buffer.ReadRange(rowOffset, count), r * RowH);
        }
    }

    /// <summary>Paints what is drawn once rather than per row — a rule, say.</summary>
    protected virtual void RenderFrame(DrawingContext context, HexViewModel page) { }

    /// <summary>Paints one row: <paramref name="bytes"/> from <paramref name="rowOffset"/>, its top at <paramref name="y"/>.</summary>
    protected abstract void RenderRow(DrawingContext context, HexViewModel page, long rowOffset, byte[] bytes, double y);

    /// <summary>Outlines the cursor's cell, or fills a selected one, behind the text.</summary>
    protected void MarkCell(DrawingContext context, HexViewModel page, long offset, Rect cell)
    {
        if (page.IsSelected(offset))
            context.FillRectangle(SelectionBrush, cell);
        else if (offset == page.CursorOffset && CursorPen is { } pen)
            context.DrawRectangle(null, pen, cell.Deflate(new Thickness(0, 1, 1, 1)));
    }

    // ── Pointer ───────────────────────────────────────────────────────────────

    /// <summary>The byte under <paramref name="point"/>, or -1 off the bytes.</summary>
    protected abstract long OffsetAt(Point point);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Page is not { } page) return;

        var point = e.GetCurrentPoint(this);
        long offset = OffsetAt(point.Position);
        Focus();
        if (offset < 0) return;

        if (point.Properties.IsLeftButtonPressed)
        {
            page.MoveCursor(offset, extend: (e.KeyModifiers & KeyModifiers.Shift) != 0);
            e.Pointer.Capture(this);
            e.Handled = true;
        }
        else if (point.Properties.IsRightButtonPressed && !page.IsSelected(offset))
        {
            // The menu a right-click opens acts on what was clicked; a press inside the selection keeps the selection to act on.
            page.MoveCursor(offset, extend: false);
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (Page is not { } page || e.Pointer.Captured != this) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;

        long offset = OffsetAt(e.GetPosition(this));
        if (offset >= 0)
        {
            page.ExtendSelection(offset);
            page.EnsureCursorVisible();
        }
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.Pointer.Captured == this) e.Pointer.Capture(null);
    }

    /// <summary>The wheel scrolls by rows. A touchpad's small steps add up to a row rather than each throwing three.</summary>
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (e.Handled || Page is not { } page || e.Delta.Y == 0) return;

        _wheelRows -= e.Delta.Y * RowsPerNotch;
        long rows = (long)_wheelRows;
        if (rows != 0)
        {
            _wheelRows -= rows;
            page.ScrollToRow(page.TopRow + rows);
        }
        e.Handled = true;
    }

    // ── Keyboard ──────────────────────────────────────────────────────────────

    /// <summary>
    /// The keys both panes answer: the arrows, Page Up and Down, Home and End (with Ctrl, the file's ends) walk the cursor, Shift
    /// stretching the selection; Ctrl+A selects every byte; Delete and Backspace take bytes out where the page is editable; Ctrl+C copies
    /// — what it copies is the pane's to say (<see cref="CopyKeyCommand"/>).
    /// </summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || Page is not { } page) return;

        bool shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        bool ctrl  = (e.KeyModifiers & KeyModifiers.Control) != 0;
        long cur   = Math.Max(0, page.CursorOffset);
        long page16 = (long)page.VisibleRowCount * 16;

        switch (e.Key)
        {
            case Key.Right:    page.MoveCursor(cur + 1,  shift); break;
            case Key.Left:     page.MoveCursor(cur - 1,  shift); break;
            case Key.Down:     page.MoveCursor(cur + 16, shift); break;
            case Key.Up:       page.MoveCursor(cur - 16, shift); break;
            case Key.PageDown: page.MoveCursor(cur + page16, shift); break;
            case Key.PageUp:   page.MoveCursor(cur - page16, shift); break;
            case Key.Home:     page.MoveCursor(ctrl ? 0 : cur / 16 * 16, shift); break;
            case Key.End:      page.MoveCursor(ctrl ? long.MaxValue : cur / 16 * 16 + 15, shift); break;
            case Key.A when ctrl && !shift: page.SelectAllCommand.Execute(null); break;
            case Key.C when ctrl && !shift: CopyKeyCommand(page).Execute(null); break;
            case Key.Delete:
                if (!page.DeleteAtCursor()) return;
                break;
            case Key.Back:
                if (!page.DeleteBeforeCursor()) return;
                break;
            default: return;
        }
        e.Handled = true;
    }

    /// <summary>What Ctrl+C runs over this pane: the bytes as hex here, as text in the decoded pane.</summary>
    protected abstract System.Windows.Input.ICommand CopyKeyCommand(HexViewModel page);

    /// <summary>A bare control has no part in UI automation unless it says so — invisible to a screen reader and to a journey looking it up.</summary>
    protected override AutomationPeer OnCreateAutomationPeer() => new PanelAutomationPeer(this);

    private sealed class PanelAutomationPeer(HexPanelBase owner) : ControlAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;
        protected override bool IsControlElementCore() => true;
        protected override bool IsContentElementCore() => true;
    }
}
