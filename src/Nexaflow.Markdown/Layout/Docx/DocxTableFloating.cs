using Nexaflow.Markdown.Docx;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// Places a table floating among the text (<c>w:tblpPr</c>, 17.4.58) as Word places it: against the page, its margins or the column across, and the
/// page, its margins or where the text has come to down — aligned or offset as it says, starting on the paper — the text round it kept off it, the
/// distances it says either side.
/// </summary>
internal static class DocxTableFloating
{
    /// <summary>
    /// Where on <paramref name="page"/> a table <paramref name="width"/> wide and <paramref name="height"/> tall, floating as <paramref name="placing"/>
    /// says, stands: the box its first column's leading edge and its first row's top start — the column the text stands in being
    /// <paramref name="column"/>, the text having come <paramref name="flowY"/> down the page.
    /// </summary>
    public static LayoutRect Box(DocxTablePlacing placing, double width, double height, DocxPage page, (double X, double Width) column, double flowY)
    {
        var section = page.Section;
        var left = DocxUnits.Dip(section.Start + section.Gutter);
        var right = page.Width - DocxUnits.Dip(section.End);
        var top = DocxUnits.Dip(section.Top);
        var bottom = page.Height - DocxUnits.Dip(section.Bottom);
        var even = page.Number % 2 == 0;

        var (fromX, spanX) = placing.HorizontalAnchor switch
        {
            "page" => (0, page.Width),
            "margin" => (left, right - left),
            _ => column,
        };

        var x = Along(placing.XAlign, placing.X, fromX, spanX, width, even, "left", "center", "right");

        // Against the text a table is only ever offset, from where the paragraph it is anchored to stands; set in line, it stands there.
        var y = placing.VerticalAnchor is not ("page" or "margin") || placing.YAlign == "inline"
            ? flowY + (placing.YAlign == "inline" ? 0 : DocxUnits.Dip(placing.Y ?? 0))
            : placing.VerticalAnchor == "page"
                ? Along(placing.YAlign, placing.Y, 0, page.Height, height, even, "top", "center", "bottom")
                : Along(placing.YAlign, placing.Y, top, bottom - top, height, even, "top", "center", "bottom");

        // Wherever it says, it starts on the paper: one offset above the page's top is held at it.
        return new LayoutRect(x, Math.Max(0, y), width, height);
    }

    /// <summary>What a table floating as <paramref name="placing"/> says, standing at <paramref name="box"/>, keeps the text round it off: its box and the distances it says.</summary>
    public static DocxKeepOff KeepOff(DocxTablePlacing placing, LayoutRect box) =>
        new(box, "square", "bothSides", (DocxUnits.Dip(placing.Top), DocxUnits.Dip(placing.Bottom), DocxUnits.Dip(placing.Left), DocxUnits.Dip(placing.Right)), null);

    /// <summary>
    /// Where a table <paramref name="size"/> long stands from what it is placed against, from <paramref name="from"/> for <paramref name="span"/>: aligned
    /// as <paramref name="align"/> says — inside and outside swapping on facing even pages — else offset by <paramref name="offset"/>.
    /// </summary>
    private static double Along(string? align, double? offset, double from, double span, double size, bool even, string start, string middle, string end)
    {
        if (align is null || (align != start && align != middle && align != end && align is not ("inside" or "outside"))) return from + DocxUnits.Dip(offset ?? 0);

        if (align == middle) return from + ((span - size) / 2);
        if (align == end || (align == "outside" && !even) || (align == "inside" && even)) return from + span - size;
        return from;
    }
}
