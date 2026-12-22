using Nexaflow.Markdown.Docx;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// Draws a table's row where it falls on a page, as Word does: its rules and shading on whole pixels, and the lines of what its cells hold on the pixels
/// theirs come to there. The page's margin comes to a whole pixel first and the columns are counted from it, each edge then to its own; a rule along a
/// column's edge ends on it, where one along a row's top starts there, and a cell's words are counted from that pixel, below the whole of its row's rule.
/// </summary>
internal sealed class DocxRowDrawer(DocxBlockLaying blocks)
{
    /// <summary><paramref name="row"/> drawn where it is put down at <paramref name="at"/>.</summary>
    public LayoutTree Drawn(DocxRowDrawing row, LayoutPoint at)
    {
        var node = (DocxRow)row.Row.Node;
        var rule = DocxUnits.Dip(node.Rule);
        var build = new LayoutBuilder(blocks.Medium);
        build.Open(DocxPieceKinds.Row, row.Row, stops: LayoutStops.None);

        // The whole pixel its cells' words are counted from may stand above where the row does: its box starts there, so it takes in all it holds.
        var pixel = DocxStanding.Whole(at.Y) - at.Y;
        build.Reserves(Math.Min(0, pixel), row.Height - Math.Min(0, pixel));

        for (var index = 0; index < row.Cells.Count; index++)
        {
            var cell = row.Cells[index];
            var tall = row.Tall(index);

            // The cell's start margin stands on its leading edge: on its right in a table set right to left.
            var (start, end) = DocxBlockLaying.Margins(cell.Node);
            var inset = cell.Node.Table.RightToLeft == true ? end : start;
            var top = rule + DocxBlockLaying.TopMargin(cell.Node);

            var free = tall - rule - DocxBlockLaying.Vertical(cell.Node) - cell.Height;
            var down = cell.Node.Look.VerticalAlign switch
            {
                "center" => Math.Max(0, free / 2),
                "bottom" => Math.Max(0, free),
                _ => 0,
            };

            build.Open(DocxPieceKinds.Cell, cell.Part, new LayoutPoint(cell.X, 0), LayoutStops.None);

            var box = new LayoutRect(0, 0, cell.Width, tall);
            this.Bordered(build, row, cell, tall, at);

            // A row exactly so tall shows what stands within it, and cuts the rest.
            var cut = free < -0.01 && node.Look.HeightRule == "exact";
            if (cut) build.Open(DocxPieceKinds.Paragraph, null, default, LayoutStops.None, paints: new LayoutPaint(Clip: blocks.Medium.Rectangle(box)));
            var inside = new LayoutPoint(inset, pixel + top + down);
            build.Mount(cell.Content(tree => blocks.Stood(tree, new LayoutPoint(at.X + cell.X + inside.X, at.Y + inside.Y))), inside);
            if (cut) build.Close();
            build.Covers(box);
            build.Close();
        }

        build.Close();
        return build.Seal();
    }

    /// <summary>A cell's shading and the borders it draws (<see cref="DocxCell.Edges"/>), its row put down at <paramref name="at"/>.</summary>
    private void Bordered(LayoutBuilder build, DocxRowDrawing row, DocxBlockLaying.LaidCell cell, double tall, LayoutPoint at)
    {
        var (node, edges, rightToLeft) = (cell.Node, cell.Node.Edges, cell.Node.Table.RightToLeft == true);

        // Each edge of the cell in whole pixels of the page, said from where the cell stands.
        double Across(double x) => DocxStanding.Whole(DocxStanding.Whole(at.X) + x) - at.X - cell.X;
        double Down(double y) => DocxStanding.Whole(at.Y + y) - at.Y;

        var (left, right, top, foot) = (Across(cell.X), Across(cell.X + cell.Width), Down(0), Down(tall));
        if (DocxColours.Shaded(node.Look.Shade ?? node.Table.Shade, blocks.Types.Facts.Theme, 0xFF000000) is { } fill)
            build.Draw(new WashMark(new LayoutRect(left, top, Math.Max(right - left, 0), Math.Max(foot - top, 0)), blocks.Types.Ink(fill)));

        if (edges.Start is { } start) this.Rule(build, start, Beside(rightToLeft ? right : left, start), top, foot, down: true);
        if (edges.End is { } end) this.Rule(build, end, Beside(rightToLeft ? left : right, end), top, foot, down: true);
        foreach (var edge in edges.Top) Along(edge, top);
        foreach (var edge in edges.Bottom) Along(edge, Down(tall - (DocxUnits.Dip(edge.Border.Across) / 2)));

        blocks.Border(build, node.Look.DiagonalDown, new LayoutPoint(0, 0), new LayoutPoint(cell.Width, tall));
        blocks.Border(build, node.Look.DiagonalUp, new LayoutPoint(0, tall), new LayoutPoint(cell.Width, 0));

        // A rule along a row runs over the rules standing at either end of it.
        void Along(DocxEdge edge, double y)
        {
            var (one, other) = (Across(row.Edge(edge.Column, rightToLeft)), Across(row.Edge(edge.Column + edge.Span, rightToLeft)));
            this.Rule(build, edge.Border, y, Beside(Math.Min(one, other), edge.Border), Beside(Math.Max(one, other), edge.Border) + Pixels(edge.Border), down: false);
        }
    }

    /// <summary>The first pixel of <paramref name="border"/> run down the edge at <paramref name="x"/>: half of it, and any pixel over, before the edge.</summary>
    private static double Beside(double x, DocxBorder border) => x - Math.Ceiling(Pixels(border) / 2);

    /// <summary>How many pixels thick a rule or a gap <paramref name="points"/> thick is drawn: the whole ones it comes to, and never none.</summary>
    private static double Pixels(double points) => Math.Max(1, Math.Floor(DocxUnits.Dip(points) + 0.001));

    /// <summary>How many pixels thick <paramref name="border"/> is drawn altogether.</summary>
    private static double Pixels(DocxBorder border) => border.Bands.Sum(Pixels);

    /// <summary>Draws <paramref name="border"/> in whole pixels, <paramref name="first"/> its first, running <paramref name="from"/> one place <paramref name="to"/> another.</summary>
    private void Rule(LayoutBuilder build, DocxBorder border, double first, double from, double to, bool down)
    {
        if (to <= from) return;

        var ink = blocks.Types.Ink(blocks.Types.Facts.Theme.Resolved(border.Color) ?? 0xFF000000);
        var dashes = DocxBlockLaying.Dashes(border);
        var bands = border.Bands;
        var across = first;
        for (var band = 0; band < bands.Count; band++)
        {
            var thick = Pixels(bands[band]);
            if (band % 2 == 0) this.Rule(build, ink, dashes, across, thick, from, to, down);
            across += thick;
        }
    }

    /// <summary>Draws one rule <paramref name="thick"/> pixels thick, <paramref name="across"/> its first, broken into <paramref name="dashes"/> where it has any.</summary>
    private void Rule(LayoutBuilder build, LayoutInk ink, double[] dashes, double across, double thick, double from, double to, bool down)
    {
        if (dashes.Length == 0)
        {
            var rule = down ? new LayoutRect(across, from, thick, to - from) : new LayoutRect(from, across, to - from, thick);
            build.Draw(new GeometryMark(blocks.Medium.Rectangle(rule), ink, null));
            return;
        }

        var middle = across + (thick / 2);
        var line = down ? blocks.Medium.Line(new LayoutPoint(middle, from), new LayoutPoint(middle, to)) : blocks.Medium.Line(new LayoutPoint(from, middle), new LayoutPoint(to, middle));
        build.Draw(new GeometryMark(line, null, blocks.Medium.Stroke(ink, thick, dashes, DocxBlockLaying.Broken)));
    }
}
