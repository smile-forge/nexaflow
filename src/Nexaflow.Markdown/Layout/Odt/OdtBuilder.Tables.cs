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
    /// together — and the rows it repeats laid before each row that opens a page it runs onto.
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

        var slices = new List<OdtSlice>(rows.Count);
        var repeats = new List<OdtSlice>();

        for (var row = 0; row < rows.Count; row++)
        {
            // What goes where the row goes — the notes its cells cite, the frames anchored in them — is known without laying it.
            List<OdtSlice>? notes = null;
            List<OdtFloat>? floats = null;

            foreach (var cell in cells.Where(cell => cell.Row == row))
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

            var at = row;
            var slice = new OdtSlice(() => Row(rows[at], cells, at, lefts, widths.Count, heights, wide), heights[row])
            {
                X = x,
                Notes = notes,
                Floats = floats,
                Source = (rows[row].Part.Start, rows[row].Part.End),
            };

            // A cell covering the rows after this one keeps them with it.
            slice.KeepWithNext = rows[row].Heading || cells.Any(cell => cell.Row <= row && cell.Row + cell.Rows - 1 > row) || rows[row].Look.KeepTogether;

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

    /// <summary>A row laid: what is washed behind it, and every cell starting in it, a cell covering rows drawn as tall as all of them.</summary>
    private LayoutTree Row((ContentPart Part, OdtRowLook Look, bool Heading) row, List<Celled> cells, int at, double[] lefts, int columns,
                           double[] heights, double wide)
    {
        var into = new LayoutBuilder(Medium);
        into.Open(OdtPieceKinds.Row, row.Part, stops: LayoutStops.None);

        if (row.Look.Background is { } wash) into.Draw(new WashMark(new LayoutRect(0, 0, wide, heights[at]), Ink(wash)));

        foreach (var cell in cells.Where(cell => cell.Row == at))
        {
            var left = lefts[cell.Column];
            var across = lefts[Math.Min(cell.Column + cell.Columns, columns)] - left;
            var down = Enumerable.Range(at, Math.Min(cell.Rows, heights.Length - at)).Sum(index => heights[index]);

            Cell(into, cell, left, across, down);
        }

        into.Close();
        return into.Seal();
    }

    /// <summary>One cell drawn in its row: its wash, its borders, and what it holds set where its vertical alignment puts it.</summary>
    private void Cell(LayoutBuilder into, Celled cell, double left, double across, double down)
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

        foreach (var slice in cell.Slices)
        {
            y += slice.Before;
            into.Graft(slice.Tree, new LayoutPoint(inset + slice.X, y));
            y += slice.Height + slice.After;
        }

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

    /// <summary>The table's rows in order — every row written once standing for as many as it repeats — and whether each is one it repeats.</summary>
    private static void Rows(ContentPart holder, bool heading, List<(ContentPart Part, OdtRowLook Look, bool Heading)> rows)
    {
        foreach (var part in Elements(holder))
        {
            var element = Element(part);

            if (element.Is(Table.TableRow))
            {
                var times = Math.Clamp(int.TryParse(element[Table.NumberRowsRepeated], out var n) ? n : 1, 1, MostRepeated);
                var look = element.Worked as OdtRowLook ?? OdtRowLook.Unsaid;
                for (var at = 0; at < times; at++) rows.Add((part, look, heading));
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
    /// and rows it spans, and a column covered by a cell above it passed over.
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
                var covering = element.Is(Table.CoveredTableCell);
                if (!covering && !element.Is(Table.TableCell)) continue;

                var times = Math.Clamp(int.TryParse(element[Table.NumberColumnsRepeated], out var n) ? n : 1, 1, MostRepeated);

                for (var time = 0; time < times && column < width; time++)
                {
                    while (column < width && covered.Contains((row, column))) column++;
                    if (column >= width) break;

                    if (covering)
                    {
                        column++;
                        continue;
                    }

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
}
