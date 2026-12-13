using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Odt.Stages;

using static Nexaflow.Markdown.Odt.Stages.OdtNames;

namespace Nexaflow.Markdown.Layout.Odt;

public sealed partial class OdtBuilder
{
    /// <summary>The most times a column or a row written once is repeated in what is laid — a spreadsheet's thousand blank columns are not.</summary>
    private const int MostRepeated = 256;

    /// <summary>One cell of a table as it is laid: where it starts across and down, how many columns and rows it covers, and what it holds.</summary>
    private sealed record Celled(ContentPart Part, OdtCellLook Look, int Column, int Row, int Columns, int Rows)
    {
        public List<OdtSlice> Slices { get; set; } = [];

        public double Height { get; set; }
    }

    /// <summary>
    /// A table: as wide as it says, where it says; its columns as wide as they say, or their shares of it; a slice for each row, every cell in
    /// it laid at its columns' width and the row as tall as its tallest cell — a cell covering rows drawn with the first and keeping them
    /// together — and the rows it repeats laid before each row that opens a page it runs onto; a row that may break across pages parted where
    /// its page ends (<see cref="Parted"/>).
    /// </summary>
    private List<OdtSlice> Tabled(ContentPart table, double width)
    {
        var look = Element(table).Worked as OdtTableLook ?? new OdtTableLook();
        if (look.Hidden) return [];

        var k = K;
        var marginLeft = look.Box.MarginLeft * k;
        var marginRight = look.Box.MarginRight * k;
        var room = Math.Max(width - marginLeft - marginRight, k * 12);

        var wide = look.Width is { } exact ? exact * k : look.RelativeWidth is { } share ? width * share : room;
        if (look.Align == "margins") wide = room;

        var x = look.Align switch
        {
            "center" => (width - wide) / 2,
            "right" => width - marginRight - wide,
            _ => marginLeft,
        };

        var columns = Columns(table);
        var widths = Widths(columns, wide);
        var rows = new List<(ContentPart Part, OdtRowLook Look, bool Heading)>();
        Rows(table, heading: false, rows);

        if (rows.Count == 0 || widths.Count == 0) return [];

        var cells = Cells(rows, widths.Count);
        var lefts = new double[widths.Count + 1];
        for (var at = 0; at < widths.Count; at++) lefts[at + 1] = lefts[at] + widths[at];

        foreach (var cell in cells)
        {
            var across = lefts[Math.Min(cell.Column + cell.Columns, widths.Count)] - lefts[cell.Column];
            var inner = Math.Max(across - (cell.Look.Box.Across * k), k * 4);

            // A cell showing its value shows it in its first paragraph's look, in place of what its paragraphs say.
            cell.Slices = cell.Look.Shown is { } shown && Elements(cell.Part).FirstOrDefault(block => Is(block, Text.P) || Is(block, Text.H)) is { } first
                ? Paragraph(first, inner, said: shown)
                : Blocks(cell.Part, inner);

            // A cell holding nothing holds the empty paragraph a word processor gives it: a line as tall as the usual paragraph's.
            if (cell.Slices.Count == 0) cell.Slices = Paragraph(cell.Part, inner, given: Unwritten);
            cell.Height = cell.Slices.Sum(slice => slice.Before + slice.Height + slice.After) + (cell.Look.Box.Down * k);
        }

        // Each row as tall as it says, or as its tallest cell covering it alone; a cell covering rows makes the last of them taller where it must.
        var heights = new double[rows.Count];
        for (var row = 0; row < rows.Count; row++)
        {
            var said = rows[row].Look;
            var tallest = cells.Where(cell => cell.Row == row && cell.Rows == 1).Select(cell => cell.Height).DefaultIfEmpty(0).Max();

            heights[row] = said.Height is { } fixedHeight ? fixedHeight * k : Math.Max(tallest, (said.MinHeight ?? 0) * k);
            if (heights[row] <= 0) heights[row] = Size(new OdtRunLook()) * 1.2;
        }

        foreach (var cell in cells.Where(cell => cell.Rows > 1))
        {
            var last = Math.Min(cell.Row + cell.Rows, rows.Count) - 1;
            var covered = Enumerable.Range(cell.Row, last - cell.Row + 1).Sum(row => heights[row]);
            if (cell.Height > covered) heights[last] += cell.Height - covered;
        }

        var looks = rows.ConvertAll(row => row.Look);
        var slices = new List<OdtSlice>(rows.Count);
        var repeats = new List<OdtSlice>();

        var grid = new Grid(lefts, widths.Count, wide, x);

        for (var row = 0; row < rows.Count; row++)
        {
            // What goes where the row goes — the notes its cells cite, the frames anchored in them — is known without laying it.
            var (notes, floats) = Riders(cells.Where(cell => cell.Row == row), lefts);

            var at = row;
            var slice = new OdtSlice(() => Row(rows[at], cells, at, lefts, widths.Count, heights, looks, wide), heights[row])
            {
                X = x,
                Notes = notes,
                Floats = floats,
                Source = (rows[row].Part.Start, rows[row].Part.End),
            };

            // A cell covering the rows after this one keeps them with it.
            slice.KeepWithNext = rows[row].Heading || cells.Any(cell => cell.Row <= row && cell.Row + cell.Rows - 1 > row) || rows[row].Look.KeepTogether;

            // A row may break across pages, as LibreOffice lets one unless it is kept together — but not one as tall as it says, a table's heading,
            // or one a cell covering rows holds to its neighbours.
            var parted = !rows[row].Heading && !rows[row].Look.KeepTogether && rows[row].Look.Height is null
                         && !cells.Any(cell => cell.Rows > 1 && cell.Row <= row && cell.Row + cell.Rows > row);
            if (parted)
            {
                var own = cells.Where(cell => cell.Row == row).ToList();
                var whole = slice;
                slice.Parting = room => Parted(rows[at], own, grid, whole, room);
            }

            if (rows[row].Heading)
            {
                slice.Repeated = true;
                repeats.Add(slice);
            }
            else if (repeats.Count > 0)
            {
                slice.Repeats = repeats;
            }

            slices.Add(slice);
        }

        slices[0].Before = look.Box.MarginTop * k;
        slices[0].BreakBefore = look.BreakBefore;
        slices[0].Master = look.MasterPage;
        slices[^1].After = look.Box.MarginBottom * k;
        slices[^1].BreakAfter = look.BreakAfter;
        slices[^1].KeepWithNext = look.KeepWithNext;

        return slices;
    }

    /// <summary>Where a table's columns stand across it, how many there are, how wide it is, and how far in it stands.</summary>
    private sealed record Grid(double[] Lefts, int Columns, double Wide, double X);

    /// <summary>What rides with a row: the notes its cells cite, and the frames anchored in them, where they stand in it.</summary>
    private (List<OdtSlice>? Notes, List<OdtFloat>? Floats) Riders(IEnumerable<Celled> cells, double[] lefts)
    {
        var k = K;
        List<OdtSlice>? notes = null;
        List<OdtFloat>? floats = null;

        foreach (var cell in cells)
        {
            var inset = ((cell.Look.Box.BorderLeft?.Width ?? 0) + cell.Look.Box.PaddingLeft) * k;
            var y = ((cell.Look.Box.BorderTop?.Width ?? 0) + cell.Look.Box.PaddingTop) * k;

            foreach (var held in cell.Slices)
            {
                y += held.Before;
                if (held.Notes is { } cited) (notes ??= []).AddRange(cited);
                if (held.Floats is { } own)
                    foreach (var drift in own) (floats ??= []).Add(drift.OnPage ? drift : drift with { X = drift.X + lefts[cell.Column] + inset + held.X, Y = drift.Y + y });
                y += held.Height + held.After;
            }
        }

        return (notes, floats);
    }

    /// <summary>
    /// A row too tall for the <paramref name="room"/> left on its page, parted as LibreOffice parts it: each cell's lines as far as fit above the
    /// page's foot — the lines its paragraphs keep together going on together — the row drawn down to the foot; and the rest of each cell a row
    /// after it, that is parted again where it must be. Null where nothing of it fits, or all of it does.
    /// </summary>
    private (OdtSlice Head, OdtSlice Tail)? Parted((ContentPart Part, OdtRowLook Look, bool Heading) row, List<Celled> cells, Grid grid, OdtSlice whole, double room)
    {
        var k = K;
        var heads = new List<Celled>(cells.Count);
        var rests = new List<Celled>(cells.Count);



        foreach (var cell in cells)
        {
            var box = cell.Look.Box;
            var y = ((box.BorderTop?.Width ?? 0) + box.PaddingTop) * k;
            var foot = room - (((box.BorderBottom?.Width ?? 0) + box.PaddingBottom) * k);
            var fits = 0;

            while (fits < cell.Slices.Count && y + cell.Slices[fits].Before + cell.Slices[fits].Height <= foot)
            {
                y += cell.Slices[fits].Before + cell.Slices[fits].Height + cell.Slices[fits].After;
                fits++;
            }

            while (fits > 0 && fits < cell.Slices.Count && cell.Slices[fits - 1].KeepWithNext) fits--;

            heads.Add(Share(cell, cell.Slices.GetRange(0, fits)));
            rests.Add(Share(cell, cell.Slices.GetRange(fits, cell.Slices.Count - fits)));
        }

        if (heads.TrueForAll(cell => cell.Slices.Count == 0) || rests.TrueForAll(cell => cell.Slices.Count == 0)) return null;

        var (headNotes, headFloats) = Riders(heads, grid.Lefts);
        var head = new OdtSlice(() => Row(row, heads, 0, grid.Lefts, grid.Columns, [room], [row.Look], grid.Wide), room)
        {
            X = grid.X,
            Notes = headNotes,
            Floats = headFloats,
            Source = whole.Source,
        };

        var tall = rests.Max(cell => cell.Height);
        var (restNotes, restFloats) = Riders(rests, grid.Lefts);
        var rest = new OdtSlice(() => Row(row, rests, 0, grid.Lefts, grid.Columns, [tall], [row.Look], grid.Wide), tall)
        {
            X = grid.X,
            Notes = restNotes,
            Floats = restFloats,
            Source = whole.Source,
            KeepWithNext = whole.KeepWithNext,
            After = whole.After,
            BreakAfter = whole.BreakAfter,
            Repeats = whole.Repeats,
        };

        rest.Parting = left => Parted(row, rests, grid, rest, left);
        return (head, rest);

        // A cell's share of its lines, a row of its own.
        Celled Share(Celled cell, List<OdtSlice> slices) =>
            new(cell.Part, cell.Look, cell.Column, 0, cell.Columns, 1)
            {
                Slices = slices,
                Height = slices.Sum(slice => slice.Before + slice.Height + slice.After) + (cell.Look.Box.Down * k),
            };
    }

    /// <summary>A row laid: what is washed behind it, and every cell starting in it, a cell covering rows drawn as tall as all of them.</summary>
    private LayoutTree Row((ContentPart Part, OdtRowLook Look, bool Heading) row, List<Celled> cells, int at, double[] lefts, int columns,
                           double[] heights, IReadOnlyList<OdtRowLook> looks, double wide)
    {
        var into = new LayoutBuilder(Medium);
        into.Open(OdtPieceKinds.Row, row.Part, stops: LayoutStops.None, paints: new LayoutPaint(Kept: new LayoutKept()));

        if (row.Look.Background is { } wash) into.Draw(new WashMark(new LayoutRect(0, 0, wide, heights[at]), Ink(wash)));

        foreach (var cell in cells.Where(cell => cell.Row == at))
        {
            var left = lefts[cell.Column];
            var across = lefts[Math.Min(cell.Column + cell.Columns, columns)] - left;
            var spanned = Enumerable.Range(at, Math.Min(cell.Rows, heights.Length - at));
            var down = spanned.Sum(index => heights[index]);

            // A row as tall as it says holds no more than that: what its cells hold past it is cut off.
            Cell(into, cell, left, across, down, clipped: spanned.Any(index => looks[index].Height is not null));
        }

        into.Close();
        return into.Seal();
    }

    /// <summary>
    /// One cell drawn in its row: its wash, its borders, and what it holds set where its vertical alignment puts it — cut off at its edges where
    /// <paramref name="clipped"/>, its rows as tall as they say whatever it holds.
    /// </summary>
    private void Cell(LayoutBuilder into, Celled cell, double left, double across, double down, bool clipped)
    {
        var k = K;
        var box = cell.Look.Box;

        into.Open(OdtPieceKinds.Cell, cell.Part, new LayoutPoint(left, 0), LayoutStops.None);

        var local = new LayoutRect(0, 0, across, down);
        if (box.Background is { } wash) into.Draw(new WashMark(local, Ink(wash)));
        Backdropped(into, box.Backdrop, local);
        Bordered(into, box, local);

        var content = cell.Height - (box.Down * k);
        var top = ((box.BorderTop?.Width ?? 0) + box.PaddingTop) * k;
        var room = down - (box.Down * k);

        top += cell.Look.VerticalAlign switch
        {
            "middle" => Math.Max(0, (room - content) / 2),
            "bottom" => Math.Max(0, room - content),
            _ => 0,
        };

        var inset = ((box.BorderLeft?.Width ?? 0) + box.PaddingLeft) * k;
        var y = top;

        if (clipped) into.Open(OdtPieceKinds.Box, stops: LayoutStops.None, paints: new LayoutPaint(Clip: Medium.Rectangle(local)));

        foreach (var slice in cell.Slices)
        {
            y += slice.Before;
            into.Graft(slice.Tree, new LayoutPoint(inset + slice.X, y));
            y += slice.Height + slice.After;
        }

        if (clipped) into.Close();

        // An empty cell is still somewhere to stand.
        if (cell.Slices.Count == 0)
        {
            into.Open(OdtPieceKinds.Box, Inside(cell.Part), new LayoutPoint(inset, top));
            into.Covers(new LayoutRect(0, 0, 1, Size(new OdtRunLook())));
            into.Close();
        }

        into.Close();
    }

    // ── The grid ────────────────────────────────────────────────────────────

    /// <summary>The table's columns in order, each written once standing for as many as it repeats.</summary>
    private static List<OdtColumnLook> Columns(ContentPart table)
    {
        var columns = new List<OdtColumnLook>();
        Gather(table);

        return columns;

        void Gather(ContentPart holder)
        {
            foreach (var part in Elements(holder))
            {
                var element = Element(part);

                if (element.Is(Table.TableColumn))
                {
                    var times = Math.Clamp(int.TryParse(element[Table.NumberColumnsRepeated], out var n) ? n : 1, 1, MostRepeated);
                    var look = element.Worked as OdtColumnLook ?? OdtColumnLook.Unsaid;
                    for (var at = 0; at < times; at++) columns.Add(look);
                }
                else if (element.Is(Table.TableColumns) || element.Is(Table.TableHeaderColumns) || element.Is(Table.TableColumnGroup))
                {
                    Gather(part);
                }
            }
        }
    }

    /// <summary>How wide each column is laid in a table <paramref name="wide"/> across: by their shares where every one says one, else their widths, made to fill it.</summary>
    private List<double> Widths(List<OdtColumnLook> columns, double wide)
    {
        if (columns.Count == 0) return [];

        if (columns.All(column => column.Share is > 0))
        {
            var shares = columns.Sum(column => column.Share!.Value);
            return [.. columns.Select(column => wide * column.Share!.Value / shares)];
        }

        var said = columns.Select(column => column.Width is { } width ? width * K : 0).ToList();
        var known = said.Sum();
        var unsaid = said.Count(width => width <= 0);

        if (unsaid > 0)
        {
            var each = Math.Max(wide - known, 0) / unsaid;
            for (var at = 0; at < said.Count; at++) if (said[at] <= 0) said[at] = each;
            known = said.Sum();
        }

        return known <= 0 ? [.. said.Select(_ => wide / said.Count)] : [.. said.Select(width => width * wide / known)];
    }

    /// <summary>
    /// The table's rows in order, and whether each is one it repeats. A row written once is laid once, whatever it says it repeats: LibreOffice's
    /// Writer reads a text document's table so, the repeating being a spreadsheet's way of writing many rows alike.
    /// </summary>
    private static void Rows(ContentPart holder, bool heading, List<(ContentPart Part, OdtRowLook Look, bool Heading)> rows)
    {
        foreach (var part in Elements(holder))
        {
            var element = Element(part);

            if (element.Is(Table.TableRow))
            {
                rows.Add((part, element.Worked as OdtRowLook ?? OdtRowLook.Unsaid, heading));
            }
            else if (element.Is(Table.TableHeaderRows))
            {
                Rows(part, heading: true, rows);
            }
            else if (element.Is(Table.TableRows) || element.Is(Table.TableRowGroup))
            {
                Rows(part, heading, rows);
            }
        }
    }

    /// <summary>
    /// Every cell of the table, where it stands in the grid: a cell written once standing for as many as it repeats, each covering the columns
    /// and rows it spans, at the first column of its row no cell before it covers. A covered cell takes no column of its own — the cell spanning
    /// it already holds its place, as LibreOffice reads it, so one written where nothing spans is passed over rather than shifting the rest.
    /// </summary>
    private static List<Celled> Cells(List<(ContentPart Part, OdtRowLook Look, bool Heading)> rows, int width)
    {
        var cells = new List<Celled>();
        var covered = new HashSet<(int Row, int Column)>();

        for (var row = 0; row < rows.Count; row++)
        {
            var column = 0;

            foreach (var part in Elements(rows[row].Part))
            {
                var element = Element(part);
                if (!element.Is(Table.TableCell)) continue;

                var times = Math.Clamp(int.TryParse(element[Table.NumberColumnsRepeated], out var n) ? n : 1, 1, MostRepeated);

                for (var time = 0; time < times && column < width; time++)
                {
                    while (column < width && covered.Contains((row, column))) column++;
                    if (column >= width) break;

                    var spans = Math.Clamp(int.TryParse(element[Table.NumberColumnsSpanned], out var c) ? c : 1, 1, width - column);
                    var down = Math.Clamp(int.TryParse(element[Table.NumberRowsSpanned], out var r) ? r : 1, 1, rows.Count - row);

                    cells.Add(new Celled(part, element.Worked as OdtCellLook ?? OdtCellLook.Unsaid, column, row, spans, down));

                    for (var below = row; below < row + down; below++)
                        for (var across = column; across < column + spans; across++)
                            if (below != row || across != column) covered.Add((below, across));

                    column += spans;
                }
            }
        }

        return cells;
    }

    /// <summary>The look of the paragraph a cell holding none is given: the document's usual paragraph, as a word processor fills an empty cell.</summary>
    private OdtParagraphLook Unwritten => _unwritten ??= Document.Sheet.Paragraph(UsualParagraph, OdtPart.Content, Document.Sheet.ParagraphText(UsualParagraph, OdtPart.Content));

    private OdtParagraphLook? _unwritten;

    /// <summary>The paragraph style a word processor gives what it writes unasked: LibreOffice's "Default Paragraph Style".</summary>
    private const string UsualParagraph = "Standard";
}
