using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Nexaflow.Features.UsbProbe.Models;

namespace Nexaflow.Features.UsbProbe.Controls;

/// <summary>
/// A hex dump of a small buffer — offset, hex and text columns — that shows structure: a
/// <see cref="Selection"/> (the record being looked at) under a <see cref="Highlight"/> (the field being looked at),
/// and reports the byte under the pointer as <see cref="HoveredOffset"/> so its owner can highlight the field that
/// byte belongs to. The two directions meet in the owner: hover a byte and the field lights up, hover a field in a
/// table and its bytes do.
/// </summary>
/// <remarks>
/// <para>
/// Only the rows in view are drawn: the control scrolls itself (<see cref="ILogicalScrollable"/>) inside a
/// <see cref="ScrollViewer"/>, a whole row at a time, so a buffer of any size costs the same per frame and moving the
/// highlight repaints without re-measuring. A highlight or selection that changes scrolls itself into view.
/// </para>
/// <para>
/// It hard-codes no colour: the brushes are properties for the host to give theme tokens. Text uses the inherited font
/// size with <see cref="FontFamily"/>, so a page's zoom reaches it.
/// </para>
/// </remarks>
public sealed class ByteFieldView : Control, ILogicalScrollable
{
    public static readonly StyledProperty<byte[]?> BytesProperty =
        AvaloniaProperty.Register<ByteFieldView, byte[]?>(nameof(Bytes));

    public static readonly StyledProperty<int> BytesPerRowProperty =
        AvaloniaProperty.Register<ByteFieldView, int>(nameof(BytesPerRow), 16, validate: n => n is >= 1 and <= 64);

    public static readonly StyledProperty<ByteSpan?> SelectionProperty =
        AvaloniaProperty.Register<ByteFieldView, ByteSpan?>(nameof(Selection));

    public static readonly StyledProperty<ByteSpan?> HighlightProperty =
        AvaloniaProperty.Register<ByteFieldView, ByteSpan?>(nameof(Highlight));

    public static readonly StyledProperty<int> HoveredOffsetProperty =
        AvaloniaProperty.Register<ByteFieldView, int>(nameof(HoveredOffset), -1, defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    public static readonly StyledProperty<FontFamily> FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner<ByteFieldView>();
    public static readonly StyledProperty<double> FontSizeProperty = TextElement.FontSizeProperty.AddOwner<ByteFieldView>();
    public static readonly StyledProperty<IBrush?> ForegroundProperty = TextElement.ForegroundProperty.AddOwner<ByteFieldView>();

    public static readonly StyledProperty<IBrush?> OffsetForegroundProperty = AvaloniaProperty.Register<ByteFieldView, IBrush?>(nameof(OffsetForeground));
    public static readonly StyledProperty<IBrush?> SelectionBrushProperty = AvaloniaProperty.Register<ByteFieldView, IBrush?>(nameof(SelectionBrush));
    public static readonly StyledProperty<IBrush?> HighlightBrushProperty = AvaloniaProperty.Register<ByteFieldView, IBrush?>(nameof(HighlightBrush));
    public static readonly StyledProperty<IBrush?> HoverBrushProperty = AvaloniaProperty.Register<ByteFieldView, IBrush?>(nameof(HoverBrush));

    static ByteFieldView()
    {
        AffectsMeasure<ByteFieldView>(BytesProperty, BytesPerRowProperty, FontFamilyProperty, FontSizeProperty);
        AffectsRender<ByteFieldView>(SelectionProperty, HighlightProperty, HoveredOffsetProperty, ForegroundProperty,
            OffsetForegroundProperty, SelectionBrushProperty, HighlightBrushProperty, HoverBrushProperty);
        ClipToBoundsProperty.OverrideDefaultValue<ByteFieldView>(true);
        FocusableProperty.OverrideDefaultValue<ByteFieldView>(false);
    }

    /// <summary>The buffer shown. Replaced, never mutated in place.</summary>
    public byte[]? Bytes { get => GetValue(BytesProperty); set => SetValue(BytesProperty, value); }

    public int BytesPerRow { get => GetValue(BytesPerRowProperty); set => SetValue(BytesPerRowProperty, value); }

    /// <summary>The record in view — a descriptor in its blob, say. Washed under everything else.</summary>
    public ByteSpan? Selection { get => GetValue(SelectionProperty); set => SetValue(SelectionProperty, value); }

    /// <summary>The field in view, drawn over the selection.</summary>
    public ByteSpan? Highlight { get => GetValue(HighlightProperty); set => SetValue(HighlightProperty, value); }

    /// <summary>The byte under the pointer, or -1. Written by the control; bind it to learn which field to highlight.</summary>
    public int HoveredOffset { get => GetValue(HoveredOffsetProperty); set => SetValue(HoveredOffsetProperty, value); }

    public FontFamily FontFamily { get => GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }
    public double FontSize { get => GetValue(FontSizeProperty); set => SetValue(FontSizeProperty, value); }
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public IBrush? OffsetForeground { get => GetValue(OffsetForegroundProperty); set => SetValue(OffsetForegroundProperty, value); }
    public IBrush? SelectionBrush { get => GetValue(SelectionBrushProperty); set => SetValue(SelectionBrushProperty, value); }
    public IBrush? HighlightBrush { get => GetValue(HighlightBrushProperty); set => SetValue(HighlightBrushProperty, value); }
    public IBrush? HoverBrush { get => GetValue(HoverBrushProperty); set => SetValue(HoverBrushProperty, value); }

    double _charWidth, _lineHeight;
    Vector _offset;
    Size _viewport, _extent;

    int Rows => Bytes is { Length: > 0 } b ? (b.Length + BytesPerRow - 1) / BytesPerRow : 0;

    int OffsetDigits => Bytes is { Length: > 0xFFFF } ? 8 : 4;

    // Columns, in characters: the offset, two spaces, three per byte with one more between the halves of a row,
    // two spaces, then one per byte of text.
    double HexLeft => (OffsetDigits + 2) * _charWidth;
    double ByteLeft(int column) => HexLeft + (column * 3 + (column >= BytesPerRow / 2 && BytesPerRow >= 8 ? 1 : 0)) * _charWidth;
    double TextLeft => ByteLeft(BytesPerRow) + 2 * _charWidth;
    double ContentWidth => TextLeft + BytesPerRow * _charWidth;

    double Line => _lineHeight > 0 ? _lineHeight : 16;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BytesProperty || change.Property == BytesPerRowProperty)
        {
            _offset = default;
            RaiseScrollInvalidated(EventArgs.Empty);
        }
        else if (change.Property == FontFamilyProperty || change.Property == FontSizeProperty) _charWidth = 0;
        else if (change.Property == SelectionProperty) Reveal(Selection);
        // A highlight the pointer made is already under the pointer; one made elsewhere (a table row) may not be.
        else if (change.Property == HighlightProperty && Highlight is { } span && !span.Contains(HoveredOffset)) Reveal(span);
    }

    void EnsureMetrics()
    {
        if (_charWidth > 0) return;
        var probe = Text("0", null);
        _charWidth = probe.WidthIncludingTrailingWhitespace;
        _lineHeight = Math.Ceiling(probe.Height + 2);
    }

    FormattedText Text(string text, IBrush? brush) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(FontFamily), FontSize, brush ?? Brushes.Transparent);

    protected override Size MeasureOverride(Size available)
    {
        EnsureMetrics();
        var extent = new Size(ContentWidth, Rows * _lineHeight);
        var viewport = new Size(
            double.IsInfinity(available.Width) ? extent.Width : available.Width,
            double.IsInfinity(available.Height) ? extent.Height : available.Height);
        UpdateScrollInfo(extent, viewport);
        return new Size(Math.Min(extent.Width, viewport.Width), Math.Min(extent.Height, viewport.Height));
    }

    protected override Size ArrangeOverride(Size final)
    {
        UpdateScrollInfo(_extent, final);
        return final;
    }

    void UpdateScrollInfo(Size extent, Size viewport)
    {
        if (extent == _extent && viewport == _viewport) return;
        _extent = extent;
        _viewport = viewport;
        _offset = new Vector(Clamp(_offset.X, extent.Width - viewport.Width), Clamp(_offset.Y, extent.Height - viewport.Height));
        RaiseScrollInvalidated(EventArgs.Empty);
    }

    static double Clamp(double value, double max) => Math.Max(0, Math.Min(value, Math.Max(0, max)));

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size)); // hit-testable everywhere
        if (Bytes is not { Length: > 0 } bytes) return;
        EnsureMetrics();

        int perRow = BytesPerRow;
        int first = Math.Max(0, (int)(_offset.Y / _lineHeight));
        int last = Math.Min(Rows - 1, (int)((_offset.Y + _viewport.Height) / _lineHeight));
        using var scrolled = context.PushTransform(Matrix.CreateTranslation(-_offset.X, -_offset.Y));

        for (int row = first; row <= last; row++)
        {
            double y = row * _lineHeight;
            int start = row * perRow, count = Math.Min(perRow, bytes.Length - start);

            Wash(context, Selection, SelectionBrush, start, count, y);
            Wash(context, Highlight, HighlightBrush, start, count, y);
            if (HoveredOffset >= start && HoveredOffset < start + count && HoverBrush is { } hover)
            {
                int column = HoveredOffset - start;
                var pen = new Pen(hover, 1);
                context.DrawRectangle(null, pen, new Rect(ByteLeft(column) - _charWidth * 0.25, y + 0.5, _charWidth * 2.5, _lineHeight - 1));
                context.DrawRectangle(null, pen, new Rect(TextLeft + column * _charWidth, y + 0.5, _charWidth, _lineHeight - 1));
            }

            context.DrawText(Text(start.ToString(OffsetDigits == 8 ? "X8" : "X4", CultureInfo.InvariantCulture), OffsetForeground ?? Foreground), new Point(0, y + 1));
            var hex = new char[count * 3 + 1];
            var text = new char[count];
            int at = 0;
            for (int i = 0; i < count; i++)
            {
                if (i == perRow / 2 && perRow >= 8) hex[at++] = ' ';
                byte b = bytes[start + i];
                hex[at++] = HexDigit(b >> 4);
                hex[at++] = HexDigit(b & 0xF);
                if (i < count - 1) hex[at++] = ' ';
                text[i] = b is >= 0x20 and < 0x7F ? (char)b : '·';
            }
            context.DrawText(Text(new string(hex, 0, at), Foreground), new Point(HexLeft, y + 1));
            context.DrawText(Text(new string(text), OffsetForeground ?? Foreground), new Point(TextLeft, y + 1));
        }
    }

    static char HexDigit(int nibble) => (char)(nibble < 10 ? '0' + nibble : 'A' + nibble - 10);

    /// <summary>Washes the part of <paramref name="span"/> on one row, in both the hex and the text columns.</summary>
    void Wash(DrawingContext context, ByteSpan? span, IBrush? brush, int rowStart, int count, double y)
    {
        if (span is not { Length: > 0 } s || brush is null) return;
        int from = Math.Max(s.Offset, rowStart), to = Math.Min(s.End, rowStart + count);
        if (from >= to) return;
        int c0 = from - rowStart, c1 = to - rowStart - 1;
        double left = ByteLeft(c0) - _charWidth * 0.5, right = ByteLeft(c1) + _charWidth * 2.5;
        context.FillRectangle(brush, new Rect(left, y, right - left, _lineHeight));
        context.FillRectangle(brush, new Rect(TextLeft + c0 * _charWidth, y, (c1 - c0 + 1) * _charWidth, _lineHeight));
    }

    /// <summary>The byte at a point, in either column, or -1.</summary>
    public int OffsetAt(Point point)
    {
        if (Bytes is not { Length: > 0 } bytes || _charWidth <= 0) return -1;
        double x = point.X + _offset.X, y = point.Y + _offset.Y;
        int row = (int)(y / _lineHeight);
        if (row < 0 || row >= Rows) return -1;

        int column = -1;
        if (x >= TextLeft && x < TextLeft + BytesPerRow * _charWidth) column = (int)((x - TextLeft) / _charWidth);
        else
            for (int c = 0; c < BytesPerRow; c++)
                if (x >= ByteLeft(c) - _charWidth * 0.5 && x < ByteLeft(c) + _charWidth * 2.5) { column = c; break; }

        int offset = row * BytesPerRow + column;
        return column < 0 || offset >= bytes.Length ? -1 : offset;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        int offset = OffsetAt(e.GetPosition(this));
        if (offset != HoveredOffset) SetCurrentValue(HoveredOffsetProperty, offset);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        SetCurrentValue(HoveredOffsetProperty, -1);
    }

    /// <summary>Scrolls just enough to show the start of <paramref name="span"/>.</summary>
    void Reveal(ByteSpan? span)
    {
        if (span is not { } s || _lineHeight <= 0 || BytesPerRow <= 0) return;
        double top = s.Offset / BytesPerRow * _lineHeight;
        double bottom = ((s.End - 1) / BytesPerRow + 1) * _lineHeight;
        if (top >= _offset.Y && bottom <= _offset.Y + _viewport.Height) return;
        Offset = new Vector(_offset.X, bottom - top > _viewport.Height || top < _offset.Y ? top : bottom - _viewport.Height);
    }

    // ── ILogicalScrollable ─────────────────────────────────────────────────────────────────────────────────

    public bool CanHorizontallyScroll { get; set; }
    public bool CanVerticallyScroll { get; set; }
    public bool IsLogicalScrollEnabled => true;
    public Size ScrollSize => new(Math.Max(1, _charWidth * 3), Line);
    public Size PageScrollSize => new(_viewport.Width, Math.Max(Line, Math.Floor(_viewport.Height / Line) * Line));
    public Size Extent => _extent;
    public Size Viewport => _viewport;

    /// <summary>Where the view stands in the dump: whole rows down, so a row is never cut across the top edge.</summary>
    public Vector Offset
    {
        get => _offset;
        set
        {
            double y = Math.Round(Clamp(value.Y, _extent.Height - _viewport.Height) / Line) * Line;
            var next = new Vector(Clamp(value.X, _extent.Width - _viewport.Width), Clamp(y, _extent.Height - _viewport.Height));
            if (next == _offset) return;
            _offset = next;
            InvalidateVisual();
            RaiseScrollInvalidated(EventArgs.Empty);
        }
    }

    public event EventHandler? ScrollInvalidated;

    public bool BringIntoView(Control target, Rect targetRect) => false;

    public Control? GetControlInDirection(NavigationDirection direction, Control? from) => null;

    public void RaiseScrollInvalidated(EventArgs e) => ScrollInvalidated?.Invoke(this, e);
}
