using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Nexaflow.Markdown.Engine;

namespace Nexaflow.Visuals.Avalonia.Text.Surface;

/// <summary>
/// Each line's number beside it, counting from <see cref="FirstNumber"/>: set in the face and size the content is set in as typed, so a number
/// stands on its line's first row as the line's own characters do; right-aligned in a column as wide as the document's last number; and beside
/// only the first row of a line wrapped onto several.
/// </summary>
public sealed class LineNumberMargin : ContentMargin
{
    /// <summary>Room before the numbers.</summary>
    private const double Lead = 8;

    /// <summary>Room between the numbers and the page.</summary>
    private const double Gap = 12;

    /// <summary>The fewest digits the column is wide enough for, so a short document's column does not widen as it grows past nine lines.</summary>
    private const int FewestDigits = 2;

    /// <summary>
    /// The number the document's first line is given: one, unless the document is a stretch of something longer — a window onto a file — whose
    /// lines are numbered as lines of the whole of it.
    /// </summary>
    public static readonly StyledProperty<long> FirstNumberProperty = AvaloniaProperty.Register<LineNumberMargin, long>(nameof(FirstNumber), 1L);

    public static readonly StyledProperty<IBrush?> ForegroundProperty = AvaloniaProperty.Register<LineNumberMargin, IBrush?>(nameof(Foreground));

    static LineNumberMargin()
    {
        AffectsMeasure<LineNumberMargin>(FirstNumberProperty);
        AffectsRender<LineNumberMargin>(FirstNumberProperty, ForegroundProperty);
    }

    public long FirstNumber
    {
        get => GetValue(FirstNumberProperty);
        set => SetValue(FirstNumberProperty, value);
    }

    /// <summary>What the numbers are drawn in: the theme's muted text, unless set — and where the theme has none, the ink the surface's text is set in.</summary>
    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public LineNumberMargin() => Bind(ForegroundProperty, this.GetResourceObservable("TextMutedBrush", value => value as IBrush));

    /// <summary>As wide as the document's last line's number, set as the numbers are, with room either side.</summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        if (Surface is not { } surface) return default;

        var digits = Math.Max(FewestDigits, (FirstNumber - 1 + surface.Editor.Written.LinesWritten).ToString(CultureInfo.InvariantCulture).Length);

        return new Size(Lead + Numeral(surface, new string('0', digits), Brushes.Transparent).WidthIncludingTrailingWhitespace + Gap, 0);
    }

    protected override void Draw(DrawingContext drawing, IReadOnlyList<ShownLine> lines)
    {
        if (Surface is not { } surface) return;

        var ink = Foreground ?? surface.TypedIn.Ink;

        foreach (var line in lines)
        {
            var number = Numeral(surface, (FirstNumber - 1 + line.Number).ToString(CultureInfo.InvariantCulture), ink);
            drawing.DrawText(number, new Point(Bounds.Width - Gap - number.WidthIncludingTrailingWhitespace, line.Top));
        }
    }

    /// <summary><paramref name="digits"/> set in the face and size the surface's content is set in as typed, as it is drawn on the page.</summary>
    private static FormattedText Numeral(NexaTextSurface surface, string digits, IBrush ink)
    {
        var (face, size, _) = surface.TypedIn;

        return new FormattedText(digits, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, ink);
    }
}
