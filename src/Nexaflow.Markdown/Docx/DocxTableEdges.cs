namespace Nexaflow.Markdown.Docx;

/// <summary>A border drawn along some of a cell's top or foot: the grid column it starts at, how many it runs over, and the border.</summary>
internal sealed record DocxEdge(int Column, int Span, DocxBorder Border);

/// <summary>
/// The borders a cell draws, each edge it shares with another cell settled between them (<see cref="DocxTableEdges"/>): its top and its start, and its
/// foot and its end only where no cell stands past them — so every edge of a table is drawn once, by one cell.
/// </summary>
internal sealed record DocxCellEdges(IReadOnlyList<DocxEdge> Top, IReadOnlyList<DocxEdge> Bottom, DocxBorder? Start, DocxBorder? End)
{
    public static DocxCellEdges None { get; } = new([], [], null, null);

    public bool Equals(DocxCellEdges? other) =>
        other is not null && Top.SequenceEqual(other.Top) && Bottom.SequenceEqual(other.Bottom) && Equals(Start, other.Start) && Equals(End, other.End);

    public override int GetHashCode() => HashCode.Combine(Top.Count, Bottom.Count, Start, End);
}

/// <summary>
/// Settles which border each edge of a table's cells is drawn with: a cell's own where it writes one, else its table's — the outer border on the
/// table's edges, the inside one between cells — and, of the two an edge between cells is given, the one that says more (<see cref="Settled"/>): so one
/// side saying none leaves the other's drawn. Worked out on the grid, so a cell under several cells, or beside a merged one, has each stretch of its edge from the cell that stands there.
/// </summary>
internal static class DocxTableEdges
{
    /// <summary>The edges each of <paramref name="rows"/>' cells draws, a row of them to each row.</summary>
    public static DocxCellEdges[][] Of(IReadOnlyList<IReadOnlyList<DocxCell>> rows)
    {
        var columns = 0;
        foreach (var row in rows)
            foreach (var cell in row) columns = Math.Max(columns, cell.Column + cell.Span);

        // The cell standing in each place of the grid: a merged one in every row it reaches.
        var standing = new DocxCell?[rows.Count, columns];
        for (var r = 0; r < rows.Count; r++)
            foreach (var cell in rows[r])
                for (var down = r; down < Math.Min(rows.Count, r + cell.Down); down++)
                    for (var c = cell.Column; c < cell.Column + cell.Span; c++) standing[down, c] = cell;

        var edges = new DocxCellEdges[rows.Count][];
        for (var r = 0; r < rows.Count; r++)
        {
            edges[r] = new DocxCellEdges[rows[r].Count];
            for (var at = 0; at < edges[r].Length; at++) edges[r][at] = Edges(rows[r][at], standing, r);
        }

        return edges;
    }

    /// <summary>How thick the rule along the top of a row is, in points: the thickest its cells draw there, which the row stands its words below.</summary>
    public static double Rule(IEnumerable<DocxCellEdges> row)
    {
        var rule = 0.0;
        foreach (var cell in row)
            foreach (var edge in cell.Top) rule = Math.Max(rule, edge.Border.Across);

        return rule;
    }

    /// <summary>How thick the rule along a table's foot is, in points: the thickest drawn by the cells of <paramref name="rows"/> reaching it, as <paramref name="edges"/> settles them.</summary>
    public static double Under(IReadOnlyList<IReadOnlyList<DocxCell>> rows, DocxCellEdges[][] edges)
    {
        var under = 0.0;
        for (var r = 0; r < rows.Count; r++)
            for (var at = 0; at < rows[r].Count; at++)
                if (r + rows[r][at].Down >= rows.Count)
                    foreach (var edge in edges[r][at].Bottom) under = Math.Max(under, edge.Border.Across);

        return under;
    }

    private static DocxCellEdges Edges(DocxCell cell, DocxCell?[,] standing, int r)
    {
        // One merged into the cell above draws nothing of its own.
        if (cell.Down == 0) return DocxCellEdges.None;

        var (own, table) = (cell.Look.Borders, cell.Table);
        var (rows, columns, foot, after) = (standing.GetLength(0), standing.GetLength(1), r + cell.Down, cell.Column + cell.Span);

        var top = Along(cell, c => r == 0 ? own?.Top ?? table.Borders?.Top : standing[r - 1, c] is { } above
            ? Settled(above.Look.Borders?.Bottom, above.Table.InsideHorizontal, own?.Top, table.InsideHorizontal)
            : own?.Top ?? table.InsideHorizontal);
        var bottom = Along(cell, c => foot >= rows ? own?.Bottom ?? table.Borders?.Bottom : standing[foot, c] is null ? own?.Bottom : null);

        var start = cell.Column > 0 && standing[r, cell.Column - 1] is { } before
            ? Settled(before.Look.Borders?.End, before.Table.InsideVertical, own?.Start, table.InsideVertical)
            : own?.Start ?? table.Borders?.Start;
        var end = after < columns && standing[r, after] is not null ? null : own?.End ?? table.Borders?.End;

        return new DocxCellEdges(top, bottom, Drawn(start), Drawn(end));
    }

    /// <summary>What <paramref name="said"/> says of each column <paramref name="cell"/> stands over, columns side by side with the same border as one edge.</summary>
    private static List<DocxEdge> Along(DocxCell cell, Func<int, DocxBorder?> said)
    {
        var edges = new List<DocxEdge>(1);
        for (var c = cell.Column; c < cell.Column + cell.Span; c++)
        {
            if (Drawn(said(c)) is not { } border) continue;

            if (edges.Count > 0 && edges[^1] is { } last && last.Column + last.Span == c && last.Border.Equals(border)) edges[^1] = last with { Span = last.Span + 1 };
            else edges.Add(new DocxEdge(c, 1, border));
        }

        return edges;
    }

    /// <summary>
    /// Which border an edge between two cells is drawn with, each saying one of its own, or its table's inside one standing where it says nothing: the wider
    /// of the two; of two as wide, one a cell writes over one a table gives, and else the one before.
    /// </summary>
    private static DocxBorder? Settled(DocxBorder? before, DocxBorder? insideBefore, DocxBorder? after, DocxBorder? insideAfter)
    {
        if (Drawn(before ?? insideBefore) is not { } one) return after ?? insideAfter;
        if (Drawn(after ?? insideAfter) is not { } other) return one;

        return other.Width > one.Width || (other.Width == one.Width && before is null && after is not null) ? other : one;
    }

    private static DocxBorder? Drawn(DocxBorder? border) => border is { IsNone: false } ? border : null;
}
