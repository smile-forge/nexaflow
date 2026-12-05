using System.Globalization;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>One line set by Avalonia's type engine, unbroken, asked where its letters stand — as tall as WPF stands a line of its face.</summary>
internal sealed class AvaloniaLine : ShapedLine
{
    private readonly TextLine _line;
    private readonly double _height;

    public AvaloniaLine(string line, AvaloniaFace face, double size)
    {
        var setting = Run(face, size);
        _line = TextFormatter.Current.FormatLine(new RunSource(line, FacedStretches.Of(line, [(0, setting)])), 0, double.PositiveInfinity,
                                                 new LineSetting(setting, TextAlignment.Left, TextWrapping.NoWrap), null)
                ?? throw new InvalidOperationException("a line set to nothing");
        _height = face.Tables is { } tables ? tables.LineSpacing * size : _line.Height;
    }

    public override double Height => _height;

    public override LayoutRect Letter(int index)
    {
        var bounds = LayoutRect.Empty;
        foreach (var piece in _line.GetTextBounds(index, 1))
        {
            var box = piece.Rectangle;
            if (box.Width <= 0) continue;

            bounds = LayoutRect.Union(bounds, new LayoutRect(box.X, 0, box.Width, _height));
        }

        return bounds;
    }

    public override void Dispose() => _line.Dispose();

    /// <summary>How a line's characters are set: one face, one size, in no colour of their own — only where they stand is asked.</summary>
    internal static TextRunProperties Run(AvaloniaFace face, double size) =>
        new GenericTextRunProperties(face.Typeface, size, null, Brushes.Black, null, BaselineAlignment.Baseline, CultureInfo.CurrentCulture, null);
}

/// <summary>Words measured by the same cache every Avalonia builder measures words by.</summary>
internal sealed class AvaloniaMeasure(TextWidths.In widths) : TextMeasure
{
    public override (double Width, double Advance) Of(ReadOnlySpan<char> text) => widths.Of(text);
}
