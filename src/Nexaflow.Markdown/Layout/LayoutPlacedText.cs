namespace Nexaflow.Markdown.Layout;

/// <summary>
/// Words whose letters stand where something else already put them — over ink a language drew itself, at the places it drew each
/// letter — so nothing is shaped to know where they are. Each character has its stretch along the line, measured from where the
/// line begins; the line is one, set as it was placed, so there is no room to break it into and no alignment to change.
///
/// <para>
/// The medium never shaped it, and so never paints, outlines or covers it: it is what a press, a drag and a search land on over ink
/// laid some other way, never a run of text a medium draws.
/// </para>
/// </summary>
public sealed class LayoutPlacedText : IShapedText
{
    private readonly double[] _from;
    private readonly double[] _to;

    /// <param name="text">What it says.</param>
    /// <param name="from">Where each character's stretch along the line begins.</param>
    /// <param name="to">Where each ends.</param>
    /// <param name="height">How tall each letter stands, top to bottom.</param>
    /// <param name="baseline">How far below the top the letters stand on their line.</param>
    public LayoutPlacedText(string text, double[] from, double[] to, double height, double baseline)
    {
        if (from.Length != text.Length || to.Length != text.Length)
            throw new ArgumentException("Every character has a stretch along the line.", nameof(from));

        Text = text;
        _from = from;
        _to = to;
        Height = height;
        Baseline = baseline;

        var reach = 0.0;
        foreach (var end in to) reach = Math.Max(reach, end);
        Width = reach;
    }

    public string Text { get; }

    /// <inheritdoc/>
    /// <remarks>As far as its furthest letter reaches: a space stands where it was placed, trailing or not.</remarks>
    public double Width { get; }

    public double WidthWithSpace => Width;

    public double Height { get; }

    public double Baseline { get; }

    public double Extent => Height;

    public double Overhang => 0;

    public double Room => double.PositiveInfinity;

    public LayoutAlign Align => LayoutAlign.Left;

    public bool CutShort => false;

    /// <inheritdoc/>
    /// <remarks>Its letters stay where they were placed: there is nothing to break or align.</remarks>
    public void Bound(double room, LayoutAlign align)
    {
    }

    public LayoutRect Covers(LayoutPoint at, int from, int count)
    {
        var start = Math.Max(from, 0);
        var end = Math.Min(from + count, Text.Length);
        if (end <= start) return LayoutRect.Empty;

        // Placed letters can overlap or step back along the line, so a stretch reaches from its leftmost letter to its rightmost.
        double left = double.PositiveInfinity, right = double.NegativeInfinity;
        for (var index = start; index < end; index++)
        {
            left = Math.Min(left, _from[index]);
            right = Math.Max(right, _to[index]);
        }

        return new LayoutRect(at.X + left, at.Y, Math.Max(right - left, 0), Height);
    }
}
