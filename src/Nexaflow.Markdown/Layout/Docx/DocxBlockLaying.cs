using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// Lays one block of a document — a paragraph or a table — at a width, as a tree that holds what a page puts down: a paragraph's lines,
/// each mounted where it stands in the paragraph; a table's rows, each mounted where it stands in the table, its cells' borders, shading and
/// lines inside it. Where a page puts each line or row is the paging's (<see cref="DocxPaging"/>); this lays what goes where.
/// </summary>
internal sealed class DocxBlockLaying(DocxTypesetting types, IDocxObjects objects, StageMemory? memory = null, bool readOnly = false,
                                      Func<ContentPart, double, Exception, (LayoutTree Tree, double Height)>? asWritten = null)
{
    private readonly DocxLineSetter _lines = new(types);

    /// <summary>What it lays in.</summary>
    public ILayoutMedium Medium => types.Medium;

    /// <summary>The usual room either side of a cell's words, where its table says none: a little under a tenth of an inch.</summary>
    private const double UsualCellMargin = 5.4;

    /// <summary><paramref name="block"/>, in the part named <paramref name="inPart"/>, laid <paramref name="width"/> wide — or null for nothing that lays.</summary>
    /// <summary>
    /// <paramref name="block"/> laid <paramref name="width"/> wide, where <paramref name="place"/> says it stands on a page — a header's, a
    /// footer's, a note's — or nowhere in particular. Laid where it stands, it is laid once for every place only where it shows something
    /// worked out there, a page number; else once, whatever page asks — so a header's table lays the line with the number in it on every
    /// page, and its other cells once.
    /// </summary>
    public (LayoutTree Tree, double Height)? Lay(ContentPart block, string inPart, double width, DocxPlace? place = null)
    {
        if (place is null) return this.Kept(block, inPart, width, null);

        if (!_dynamic.TryGetValue(block, out var dynamic))
            _dynamic[block] = dynamic = block.Node.SelfAndDescendants().Any(node => node is DocxRun { Field.Field.Dynamic: true });

        var placed = dynamic ? place : null;
        var key = (block, width, placed);
        if (_placed.TryGetValue(key, out var known)) return known;

        return _placed[key] = this.Kept(block, inPart, width, placed);
    }

    /// <summary>
    /// <paramref name="block"/> laid <paramref name="width"/> wide at <paramref name="place"/> — kept from one laying to the next by the block
    /// itself, where the document keeps its builder's work (<see cref="StageMemory"/>), and set down again for where it now stands: a block
    /// read as it was is the same object, everything worked out about it with it, so what it was laid as is what it lays as.
    /// </summary>
    private (LayoutTree Tree, double Height)? Kept(ContentPart block, string inPart, double width, DocxPlace? place)
    {
        if (memory is null) return Laid(block, inPart, width, place);

        var layings = memory.Recalled<BlockLayings>(typeof(DocxBlockLaying), block.Node);
        // Kept by the block itself, so it is the very block laid: put down again from how it was first laid, each part found only when asked after.
        if (layings is not null && layings.Laid.TryGetValue((width, place), out var last) && last.IsReadOnly == readOnly && last.Placed(block) is { } placed)
            return (placed.Tree, last.Height);

        var laid = Laid(block, inPart, width, place);
        if (laid is { } made)
        {
            if (layings is null) memory.Keep(typeof(DocxBlockLaying), block.Node, layings = new BlockLayings());
            layings.Laid[(width, place)] = new KeptLaying(block, made.Tree, made.Height, width, [], width, readOnly);
        }

        return laid;
    }

    /// <summary>What a block was laid as, at each width and place it was laid at.</summary>
    private sealed class BlockLayings
    {
        public Dictionary<(double Width, DocxPlace? Place), KeptLaying> Laid { get; } = [];
    }

    /// <summary>What was laid standing somewhere on a page, by where — for a block showing something worked out there — and which blocks do.</summary>
    private readonly Dictionary<(ContentPart Block, double Width, DocxPlace? Place), (LayoutTree Tree, double Height)?> _placed = [];
    private readonly Dictionary<ContentPart, bool> _dynamic = [];

    /// <summary>
    /// <paramref name="block"/> laid as what it is — a paragraph, a table, or what holds blocks of its own. A block that cannot be set costs that block
    /// alone (§7 of the content pipeline): it is shown as written, with why, by what the builder shows a block as written by, and the document round
    /// it is laid as Word lays it.
    /// </summary>
    private (LayoutTree Tree, double Height)? Laid(ContentPart block, string inPart, double width, DocxPlace? place)
    {
        try
        {
            switch (block.Node)
            {
                case DocxParagraph paragraph:
                    return Paragraph(block, paragraph, inPart, width, place);

                case DocxTable table:
                    return Table(block, table, inPart, width, place);

                case DocxElement { Ignored: false, Space: DocxSpaces.W, Local: "sdt" } when Content(block) is { } content:
                    return Blocks(block, content, inPart, width, place);

                case DocxElement { Ignored: false, Space: DocxSpaces.W, Local: "customXml" or "ins" or "moveTo" or "del" or "moveFrom" }:
                    return Blocks(block, block, inPart, width, place);

                default:
                    return null;
            }
        }
        catch (Exception error) when (asWritten is not null && error is not (OutOfMemoryException or OperationCanceledException))
        {
            return asWritten(block, width, error);
        }
    }

    private static ContentPart? Content(ContentPart sdt) => sdt.Children.FirstOrDefault(part => part.Node is DocxElement { Local: "sdtContent" });

    /// <summary>What holds several blocks — a content control's, a block-level change's — laid one under another, each mounted.</summary>
    private (LayoutTree, double)? Blocks(ContentPart holder, ContentPart blocks, string inPart, double width, DocxPlace? place)
    {
        var build = new LayoutBuilder(Medium);
        build.Open(DocxPieceKinds.Paragraph, holder, stops: LayoutStops.None);
        var y = 0.0;
        foreach (var child in blocks.Children)
        {
            if (Lay(child, inPart, width, place) is not { } laid) continue;
            build.Mount(new LayoutMount(laid.Tree), new LayoutPoint(0, y));
            y += laid.Height;
        }

        build.Covers(new LayoutRect(0, 0, width, y));
        build.Close();
        return (build.Seal(), y);
    }

    // ── Paragraphs ──────────────────────────────────────────────────────────

    private (LayoutTree, double) Paragraph(ContentPart part, DocxParagraph node, string inPart, double width, DocxPlace? place)
    {
        var behind = DocxColours.Shaded(node.Look.Shade, types.Facts.Theme, 0xFF000000);
        var items = DocxInlines.Of(part, node, types.Facts, inPart, objects, place);
        var lines = _lines.Set(part, node, items, width, behind);

        var build = new LayoutBuilder(Medium);
        build.Open(DocxPieceKinds.Paragraph, part, stops: LayoutStops.None);

        var y = 0.0;
        foreach (var line in lines)
        {
            build.Mount(new LayoutMount(line.Tree), new LayoutPoint(0, y));
            y += line.Height;
        }

        build.Covers(new LayoutRect(0, 0, width, y));
        build.Close();
        return (build.Seal(), y);
    }

    /// <summary>
    /// The lines of a paragraph laid as <see cref="Paragraph"/> lays it: each line's tree, where it stands in the paragraph, how tall it is,
    /// and whether a page or a column ends after it — read back off the tree, so a paragraph kept from the last laying gives them the same way.
    /// </summary>
    public static List<(LayoutMount Line, double Top, double Height, string? Breaks)> Lines(LayoutTree paragraph)
    {
        var lines = new List<(LayoutMount, double, double, string?)>();
        for (var at = 0; at < paragraph.Count; at++)
        {
            if (paragraph.MountOf(at) is not { } mount) continue;

            var root = mount.Tree.Piece(0);
            var kind = mount.Tree.KindOf(0);
            var breaks = kind.IndexOf(':') is var colon and >= 0 ? kind[(colon + 1)..] : null;
            lines.Add((mount, paragraph.Piece(at).Offset.Y, root.Box.Height, breaks));
        }

        return lines;
    }

    /// <summary>How far down <paramref name="line"/>, a line the line setter laid, its baseline stands; its foot for any other.</summary>
    public static double Baseline(LayoutTree line)
    {
        for (var at = 0; at < line.Count; at++)
            if (line.KindOf(at) == DocxPieceKinds.Baseline) return line.Piece(at).Offset.Y;

        return line.Piece(0).Box.Height;
    }

    // ── Tables ──────────────────────────────────────────────────────────────

    /// <summary>
    /// A cell as laid before its row's height is known: where it stands, how tall what it holds is, and what it holds — kept by the cell
    /// (<see cref="Kept"/>) or laid for this table alone (<see cref="Laid"/>).
    /// </summary>
    private sealed record LaidCell(ContentPart Part, DocxCell Node, double X, double Width, double Height, int Row, int Down, KeptLaying? Kept, LayoutTree? Laid)
    {
        /// <summary>What it holds, to put down in its row: the tree it was laid as, each part it names found in the cell as it now reads when asked after.</summary>
        public LayoutMount Content() => Kept is { } kept
            ? ReferenceEquals(kept.Part, Part) ? new LayoutMount(kept.Tree) : new LayoutMount(kept.Tree, kept.Part, Part)
            : new LayoutMount(Laid!);

        /// <summary>What it holds, as one thing to tell apart: the same where the cell was not laid again.</summary>
        public object Holds => (object?)Kept ?? Laid!;
    }

    /// <summary>What a cell was laid as, at each width and place it was laid at, and the narrowest it can be set: kept by the cell itself.</summary>
    private sealed class CellLayings
    {
        public Dictionary<(double Width, DocxPlace? Place), KeptLaying> Laid { get; } = [];

        public double? Narrowest { get; set; }
    }

    /// <summary>A row as it was laid, the reading it was laid from, and everything its drawing turned on besides what it holds.</summary>
    private sealed record RowLaying(ContentPart Part, LayoutTree Tree, RowShape Shape);

    /// <summary>
    /// Everything a row's drawing turns on besides the row itself: the columns and where the table stands; how tall it is and every row its cells
    /// reach down over; whether it is the first and how near the last; the cell above each of its cells, whose border it may leave to that cell;
    /// what each cell holds; where on the page it stands, and how the document is set.
    /// </summary>
    private sealed record RowShape(double[] Columns, double X0, double TableWidth, double[] Heights, bool First, int Left, DocxCell?[] Above,
                                   object[] Holds, DocxPlace? Place, bool ReadOnly, DocxFacts Facts)
    {
        public bool Same(RowShape other)
        {
            if (X0 != other.X0 || TableWidth != other.TableWidth || First != other.First || Left != other.Left || ReadOnly != other.ReadOnly) return false;
            if (!ReferenceEquals(Facts, other.Facts) || !Equals(Place, other.Place)) return false;
            if (!Columns.AsSpan().SequenceEqual(other.Columns) || !Heights.AsSpan().SequenceEqual(other.Heights)) return false;
            if (Above.Length != other.Above.Length || Holds.Length != other.Holds.Length) return false;

            for (var at = 0; at < Above.Length; at++)
                if (!ReferenceEquals(Above[at], other.Above[at])) return false;

            for (var at = 0; at < Holds.Length; at++)
                if (!ReferenceEquals(Holds[at], other.Holds[at])) return false;

            return true;
        }
    }

    private (LayoutTree, double) Table(ContentPart part, DocxTable node, string inPart, double room, DocxPlace? place)
    {
        var look = node.Look;
        var columns = Columns(part, node, room, inPart);
        var tableWidth = columns.Sum();

        var indent = look.Indent?.Within(room) is { } written ? DocxUnits.Dip(written) : 0;
        // Where the table stands from its leading edge — the right, for a table set right to left, its first column standing there.
        var rightToLeft = look.RightToLeft == true;
        var x0 = look.Justification switch
        {
            "center" => Math.Max(0, (room - tableWidth) / 2),
            "right" or "end" => Math.Max(0, room - tableWidth),
            _ => indent,
        };
        if (rightToLeft) x0 = room - tableWidth - x0;

        // Where each grid column begins, from the table's leading edge.
        var begins = new double[columns.Length + 1];
        for (var column = 0; column < columns.Length; column++) begins[column + 1] = begins[column] + columns[column];

        var rows = part.Children.SelectMany(Rows).ToList();
        var cells = new List<List<LaidCell>>(rows.Count);

        for (var r = 0; r < rows.Count; r++)
        {
            var laid = new List<LaidCell>();
            foreach (var cell in rows[r].Children.SelectMany(Cells))
            {
                if (cell.Node is not DocxCell cellNode || cellNode.Down == 0) continue;

                var before = begins[Math.Min(cellNode.Column, columns.Length)];
                var width = begins[Math.Min(cellNode.Column + cellNode.Span, columns.Length)] - begins[Math.Min(cellNode.Column, columns.Length)];
                var x = x0 + (rightToLeft ? tableWidth - before - width : before);
                var (start, end) = Margins(cellNode);
                laid.Add(Cell(cell, cellNode, x, width, Math.Max(width - start - end, 4), r, inPart, place));
            }

            cells.Add(laid);
        }

        // How tall each row is: as tall as its tallest cell — merged cells shared over the rows they reach — and as its height says.
        var heights = new double[rows.Count];
        for (var r = 0; r < rows.Count; r++)
        {
            var row = (DocxRow)rows[r].Node;
            var tallest = 0.0;
            foreach (var cell in cells[r])
            if (cell.Down == 1) tallest = Math.Max(tallest, cell.Height + Vertical(cell.Node));
            var asked = DocxUnits.Dip(row.Look.Height ?? 0);
            heights[r] = row.Look.HeightRule == "exact" && asked > 0 ? asked : Math.Max(tallest, asked);
            if (heights[r] <= 0) heights[r] = DocxUnits.Dip(types.Facts.Styles.RunDefaults.Size ?? DocxTypesetting.UsualSize) * 1.2;
        }

        for (var r = 0; r < rows.Count; r++)
            foreach (var cell in cells[r].Where(cell => cell.Down > 1))
            {
                var reach = Math.Min(rows.Count, r + cell.Down);
                var spanned = heights[r..reach].Sum();
                var needed = cell.Height + Vertical(cell.Node);
                if (needed > spanned) heights[reach - 1] += needed - spanned;
            }

        var build = new LayoutBuilder(Medium);
        build.Open(DocxPieceKinds.Table, part, stops: LayoutStops.None);

        var y = 0.0;
        for (var r = 0; r < rows.Count; r++)
        {
            build.Mount(RowAt(rows[r], cells, heights, r, columns, x0, tableWidth, place), new LayoutPoint(0, y));
            y += heights[r];
        }

        build.Covers(new LayoutRect(0, 0, room, y));
        build.Close();
        return (build.Seal(), y);
    }

    /// <summary>
    /// <paramref name="cell"/>'s content laid <paramref name="inner"/> wide — kept by the cell itself where the document keeps its builder's work, so
    /// a table laid again because one of its cells changed lays that cell alone and finds the rest as they were laid.
    /// </summary>
    private LaidCell Cell(ContentPart cell, DocxCell node, double x, double width, double inner, int row, string inPart, DocxPlace? place)
    {
        var layings = memory?.Recalled<CellLayings>(typeof(CellLayings), node);
        if (layings is not null && layings.Laid.TryGetValue((inner, place), out var kept) && kept.IsReadOnly == readOnly)
            return new LaidCell(cell, node, x, width, kept.Height, row, node.Down, kept, null);

        var (tree, height) = Stacked(cell, inPart, inner, place);
        if (memory is null) return new LaidCell(cell, node, x, width, height, row, node.Down, null, tree);

        if (layings is null) memory.Keep(typeof(CellLayings), node, layings = new CellLayings());
        var made = new KeptLaying(cell, tree, height, inner, [], inner, readOnly);
        layings.Laid[(inner, place)] = made;

        return new LaidCell(cell, node, x, width, height, row, node.Down, made, null);
    }

    /// <summary>
    /// Row <paramref name="r"/>, to put down in its table: the tree it was laid as where it stands as it stood — the same row, its cells holding what
    /// they held, set the same way among the same neighbours (<see cref="RowShape"/>) — each part it names found in the row as it now reads only when
    /// asked after; else laid again, and kept by the row.
    /// </summary>
    private LayoutMount RowAt(ContentPart row, List<List<LaidCell>> all, double[] heights, int r, double[] columns, double x0, double tableWidth, DocxPlace? place)
    {
        var cells = all[r];
        if (memory is null) return new LayoutMount(Row(row, cells, heights, r, all, x0, tableWidth));

        var reach = 1;
        foreach (var cell in cells) reach = Math.Max(reach, cell.Down);

        var above = new DocxCell?[cells.Count];
        var holds = new object[cells.Count];
        for (var at = 0; at < cells.Count; at++)
        {
            above[at] = r > 0 ? Neighbour(all, r - 1, cells[at].X, cells[at].Width)?.Node : null;
            holds[at] = cells[at].Holds;
        }

        var shape = new RowShape(columns, x0, tableWidth, heights[r..Math.Min(heights.Length, r + reach)], r == 0, Math.Min(heights.Length - r, reach + 1),
                                 above, holds, place, readOnly, types.Facts);

        if (memory.Recalled<RowLaying>(typeof(RowLaying), row.Node) is { } kept && kept.Shape.Same(shape))
            return ReferenceEquals(kept.Part, row) ? new LayoutMount(kept.Tree) : new LayoutMount(kept.Tree, kept.Part, row);

        var tree = Row(row, cells, heights, r, all, x0, tableWidth);
        memory.Keep(typeof(RowLaying), row.Node, new RowLaying(row, tree, shape));

        return new LayoutMount(tree);
    }

    /// <summary>The rows of a table, through whatever holds them.</summary>
    private static IEnumerable<ContentPart> Rows(ContentPart part) => part.Node switch
    {
        DocxRow => [part],
        DocxElement { Local: "sdt" or "sdtContent" or "customXml" or "ins" or "del" or "moveTo" or "moveFrom" } => part.Children.SelectMany(Rows),
        _ => [],
    };

    /// <summary>The cells of a row, through whatever holds them.</summary>
    private static IEnumerable<ContentPart> Cells(ContentPart part) => part.Node switch
    {
        DocxCell => [part],
        DocxElement { Local: "sdt" or "sdtContent" or "customXml" } => part.Children.SelectMany(Cells),
        _ => [],
    };

    /// <summary>The widths of the table's grid's columns, in device-independent pixels: as its grid says, brought within the room where it is wider and not fixed.</summary>
    private double[] Columns(ContentPart part, DocxTable node, double room, string inPart)
    {
        var grid = node.Grid.Select(DocxUnits.Dip).ToArray();
        var count = Math.Max(grid.Length, Widest(part.Node));

        if (grid.Length < count || grid.Sum() <= 0)
        {
            var width = node.Look.Width?.Within(room / DocxUnits.PerPoint) is { } asked and > 0 ? DocxUnits.Dip(asked) : room;
            var known = grid.Where(column => column > 0).ToArray();
            var share = (width - known.Sum()) / Math.Max(1, count - known.Length);
            grid = [.. Enumerable.Range(0, count).Select(column => column < grid.Length && grid[column] > 0 ? grid[column] : Math.Max(share, 12))];
        }

        // A table not fixed in its widths fits its columns to what they hold, as Word does: none narrower than its longest word, whatever the
        // grid says, and the whole brought within its room by giving up what each column has beyond that.
        var fits = node.Look.Layout != "fixed";
        var least = fits ? Least(part, grid.Length, inPart) : new double[grid.Length];
        if (fits)
            for (var column = 0; column < grid.Length; column++)
                grid[column] = Math.Max(grid[column], least[column]);

        var total = grid.Sum();
        if (fits && total > room + 1 && total > 0)
        {
            var spare = 0.0;
            for (var column = 0; column < grid.Length; column++) spare += grid[column] - least[column];

            var over = total - room;
            grid = spare > over
                ? [.. grid.Select((column, at) => column - ((column - least[at]) * over / spare))]
                : least;
            total = grid.Sum();
        }

        if (node.Look.Width is { Kind: "pct" } percent && percent.Within(room) is { } wanted && Math.Abs(wanted - total) > 1 && total > 0)
            grid = [.. grid.Select(column => column * wanted / total)];

        return grid;
    }

    /// <summary>
    /// How many grid columns the widest of a table's rows spans — one for a table with no rows — counted from the nodes, so no row's parts are made
    /// to count it.
    /// </summary>
    private static int Widest(ContentNode table)
    {
        var widest = Rowed(table);
        return widest < 0 ? 1 : widest;

        // The widest row under a holder, or -1 where it holds none.
        static int Rowed(ContentNode holder)
        {
            var widest = -1;
            foreach (var child in holder.Children)
                widest = Math.Max(widest, child switch
                {
                    DocxRow row => Cells(row),
                    DocxElement { Local: "sdt" or "sdtContent" or "customXml" or "ins" or "del" or "moveTo" or "moveFrom" } => Rowed(child),
                    _ => -1,
                });

            return widest;
        }

        static int Cells(ContentNode holder)
        {
            var spans = 0;
            foreach (var child in holder.Children)
                spans += child switch
                {
                    DocxCell cell => cell.Span,
                    DocxElement { Local: "sdt" or "sdtContent" or "customXml" } => Cells(child),
                    _ => 0,
                };

            return spans;
        }
    }

    /// <summary>
    /// The narrowest each of <paramref name="count"/> columns can be set without cutting a word: as wide as the widest word any of its own cells'
    /// paragraphs holds — one character of East Asian text — with the paragraph's indents and the cell's margins either side.
    /// </summary>
    private double[] Least(ContentPart table, int count, string inPart)
    {
        var least = new double[count];
        foreach (var row in table.Children.SelectMany(Rows))
            foreach (var cell in row.Children.SelectMany(Cells))
            {
                if (cell.Node is not DocxCell { Span: 1, Down: > 0 } held || held.Column >= count) continue;

                var (start, end) = Margins(held);
                least[held.Column] = Math.Max(least[held.Column], NarrowestKept(cell, held, inPart) + start + end);
            }

        return least;
    }

    /// <summary>The widest word <paramref name="cell"/> holds (<see cref="Narrowest"/>), kept by the cell: measured once for what it holds, not for every laying of its table.</summary>
    private double NarrowestKept(ContentPart cell, DocxCell node, string inPart)
    {
        if (memory is null) return Narrowest(cell, inPart);

        var layings = memory.Recalled<CellLayings>(typeof(CellLayings), node);
        if (layings?.Narrowest is { } known) return known;

        var widest = Narrowest(cell, inPart);
        if (layings is null) memory.Keep(typeof(CellLayings), node, layings = new CellLayings());
        layings.Narrowest = widest;

        return widest;
    }

    /// <summary>The widest word the paragraphs of <paramref name="holder"/> hold, with their indents — a table inside fitting itself.</summary>
    private double Narrowest(ContentPart holder, string inPart)
    {
        var widest = 0.0;
        foreach (var child in holder.Children)
            switch (child.Node)
            {
                case DocxTable:
                    continue;

                case DocxParagraph paragraph:
                    var indents = DocxUnits.Dip(paragraph.Look.Start ?? 0) + DocxUnits.Dip(paragraph.Look.End ?? 0);
                    widest = Math.Max(widest, _lines.Widest(DocxInlines.Of(child, paragraph, types.Facts, inPart, objects, null)) + indents);
                    continue;

                default:
                    widest = Math.Max(widest, Narrowest(child, inPart));
                    continue;
            }

        return widest;
    }

    /// <summary>The room a cell leaves either side of its words.</summary>
    private static (double Start, double End) Margins(DocxCell cell)
    {
        var margins = cell.Look.Margins?.Over(cell.Table.CellMargins) ?? cell.Table.CellMargins;
        return (DocxUnits.Dip(margins?.Start?.Within(0) ?? UsualCellMargin), DocxUnits.Dip(margins?.End?.Within(0) ?? UsualCellMargin));
    }

    /// <summary>The room a cell leaves above and below its words, together.</summary>
    private static double Vertical(DocxCell cell)
    {
        var margins = cell.Look.Margins?.Over(cell.Table.CellMargins) ?? cell.Table.CellMargins;
        return DocxUnits.Dip((margins?.Top?.Within(0) ?? 0) + (margins?.Bottom?.Within(0) ?? 0));
    }

    /// <summary>What a cell holds, laid one block under another — the spacing between its paragraphs as the paging would give it.</summary>
    public (LayoutTree Tree, double Height) Stacked(ContentPart cell, string inPart, double width, DocxPlace? place)
    {
        var build = new LayoutBuilder(Medium);
        build.Open(DocxPieceKinds.Paragraph, cell, stops: LayoutStops.None);

        var y = 0.0;
        DocxParagraph? above = null;
        var blocks = cell.Children.Where(child => child.Node is DocxParagraph or DocxTable or DocxElement { Local: "sdt" or "customXml" }).ToList();
        for (var at = 0; at < blocks.Count; at++)
        {
            var block = blocks[at];
            if (Lay(block, inPart, width, place) is not { } laid) continue;

            if (block.Node is DocxParagraph paragraph)
            {
                y += DocxPaging.Before(paragraph, above, first: above is null);
                build.Mount(new LayoutMount(laid.Tree), new LayoutPoint(0, y));
                y += laid.Height;

                // The last paragraph of a cell keeps its space after it, as Word lays a cell.
                y += DocxPaging.After(paragraph, at + 1 < blocks.Count ? blocks[at + 1].Node as DocxParagraph : null);
                above = paragraph;
                continue;
            }

            build.Mount(new LayoutMount(laid.Tree), new LayoutPoint(0, y));
            y += laid.Height;
            above = null;
        }

        build.Covers(new LayoutRect(0, 0, width, y));
        build.Close();
        return (build.Seal(), y);
    }

    private LayoutTree Row(ContentPart row, List<LaidCell> cells, double[] heights, int r, List<List<LaidCell>> all, double x0, double tableWidth)
    {
        var height = heights[r];
        var build = new LayoutBuilder(Medium);
        build.Open(DocxPieceKinds.Row, row, stops: LayoutStops.None);
        build.Reserves(0, height);

        foreach (var cell in cells)
        {
            var reach = Math.Min(heights.Length, r + cell.Down);
            var tall = heights[r..reach].Sum();
            // The cell's start margin stands on its leading edge: on its right in a table set right to left.
            var (start, end) = Margins(cell.Node);
            var inset = cell.Node.Table.RightToLeft == true ? end : start;
            var margins = cell.Node.Look.Margins?.Over(cell.Node.Table.CellMargins) ?? cell.Node.Table.CellMargins;
            var top = DocxUnits.Dip(margins?.Top?.Within(0) ?? 0);

            var free = tall - Vertical(cell.Node) - cell.Height;
            var down = cell.Node.Look.VerticalAlign switch
            {
                "center" => Math.Max(0, free / 2),
                "bottom" => Math.Max(0, free),
                _ => 0,
            };

            build.Open(DocxPieceKinds.Cell, cell.Part, new LayoutPoint(cell.X, 0), LayoutStops.None);

            var box = new LayoutRect(0, 0, cell.Width, tall);
            if (DocxColours.Shaded(cell.Node.Look.Shade ?? cell.Node.Table.Shade, types.Facts.Theme, 0xFF000000) is { } fill)
                build.Draw(new WashMark(box, types.Ink(fill)));

            Edges(build, cell, all, r, heights.Length, x0, tableWidth, box);

            build.Mount(cell.Content(), new LayoutPoint(inset, top + down));
            build.Covers(box);
            build.Close();
        }

        build.Close();
        return build.Seal();
    }

    /// <summary>
    /// A cell's borders: its own where it writes them, else its table's — the outer border on the table's edges, the inside one between cells —
    /// each drawn on the cell's edge; where two cells share an edge, the one starting the other's side draws it.
    /// </summary>
    private void Edges(LayoutBuilder build, LaidCell cell, List<List<LaidCell>> all, int r, int rows, double x0, double tableWidth, LayoutRect box)
    {
        var table = cell.Node.Table;
        var own = cell.Node.Look.Borders;
        var lastRow = r + cell.Down >= rows;
        // A cell's start is its leading edge: its left, or its right in a table set right to left.
        var rightToLeft = table.RightToLeft == true;
        var atLeft = Math.Abs(cell.X - x0) < 0.5;
        var atRight = Math.Abs(cell.X + cell.Width - (x0 + tableWidth)) < 0.5;
        var firstColumn = rightToLeft ? atRight : atLeft;
        var lastColumn = rightToLeft ? atLeft : atRight;
        var (startX, endX) = rightToLeft ? (box.Width, 0.0) : (0.0, box.Width);

        var top = own?.Top ?? (r == 0 ? table.Borders?.Top : table.InsideHorizontal);
        var bottom = own?.Bottom ?? (lastRow ? table.Borders?.Bottom : table.InsideHorizontal);
        var start = own?.Start ?? (firstColumn ? table.Borders?.Start : table.InsideVertical);
        var end = own?.End ?? (lastColumn ? table.Borders?.End : table.InsideVertical);

        // A shared edge is drawn once: the cell below draws the top it shares unless the one above says more of it, and the same across.
        if (r > 0 && Neighbour(all, r - 1, cell.X, cell.Width) is { } above && Stronger(above.Node.Look.Borders?.Bottom, top)) top = null;
        if (!firstColumn && Before(all[r], cell, rightToLeft) is { } leading && Stronger(leading.Node.Look.Borders?.End, start)) start = null;

        Border(build, top, new LayoutPoint(0, 0), new LayoutPoint(box.Width, 0));
        Border(build, start, new LayoutPoint(startX, 0), new LayoutPoint(startX, box.Height));
        if (lastRow || own?.Bottom is not null) Border(build, bottom, new LayoutPoint(0, box.Height), new LayoutPoint(box.Width, box.Height));
        if (lastColumn || own?.End is not null) Border(build, end, new LayoutPoint(endX, 0), new LayoutPoint(endX, box.Height));

        Border(build, cell.Node.Look.DiagonalDown, new LayoutPoint(0, 0), new LayoutPoint(box.Width, box.Height));
        Border(build, cell.Node.Look.DiagonalUp, new LayoutPoint(0, box.Height), new LayoutPoint(box.Width, 0));
    }

    private static LaidCell? Neighbour(List<List<LaidCell>> all, int row, double x, double width)
    {
        for (var r = row; r >= 0; r--)
            foreach (var cell in all[r])
                if (cell.X < x + width - 0.5 && cell.X + cell.Width > x + 0.5 && r + cell.Down > row) return cell;

        return null;
    }

    /// <summary>The cell before <paramref name="cell"/> in its row: the nearest on its leading side — its left, or its right set right to left.</summary>
    private static LaidCell? Before(List<LaidCell> row, LaidCell cell, bool rightToLeft) => rightToLeft
        ? row.LastOrDefault(other => other.X >= cell.X + cell.Width - 0.5)
        : row.LastOrDefault(other => other.X + other.Width <= cell.X + 0.5);

    /// <summary>Whether <paramref name="one"/> says more of a shared edge than <paramref name="other"/>: drawn where the other is not, or wider.</summary>
    private static bool Stronger(DocxBorder? one, DocxBorder? other) =>
        one is { IsNone: false } && (other is null || other.IsNone || one.Width >= other.Width);

    /// <summary>Draws <paramref name="border"/> from <paramref name="from"/> to <paramref name="to"/>, as its style draws it.</summary>
    public void Border(LayoutBuilder build, DocxBorder? border, LayoutPoint from, LayoutPoint to)
    {
        if (border is null || border.IsNone) return;

        var ink = types.Ink(types.Facts.Theme.Resolved(border.Color) ?? 0xFF000000);
        var width = Math.Max(DocxUnits.Dip(border.Width), 0.5);
        var line = Medium.Line(from, to);

        ReadOnlySpan<double> dashes = border.Style switch
        {
            "dotted" => [1, 1.5],
            "dashed" or "dashSmallGap" => [3, 2],
            "dotDash" => [3, 1.5, 1, 1.5],
            "dotDotDash" => [3, 1.5, 1, 1.5, 1, 1.5],
            _ => default,
        };

        if (border.Style is "double" or "triple" or "thinThickSmallGap" or "thickThinSmallGap" or "thinThickThinSmallGap" or "thinThickMediumGap" or "thickThinMediumGap" or "thinThickLargeGap" or "thickThinLargeGap")
        {
            // Two rules, one either side of where the border runs, apart by their own width.
            var across = to.X == from.X ? new LayoutVector(width, 0) : new LayoutVector(0, width);
            build.Draw(new GeometryMark(Medium.Line(from - across, to - across), null, Medium.Stroke(ink, Math.Max(width / 2, 0.5))));
            build.Draw(new GeometryMark(Medium.Line(from + across, to + across), null, Medium.Stroke(ink, Math.Max(width / 2, 0.5))));
            if (border.Style == "triple") build.Draw(new GeometryMark(line, null, Medium.Stroke(ink, Math.Max(width / 2, 0.5))));
            return;
        }

        build.Draw(new GeometryMark(line, null, Medium.Stroke(ink, width, dashes)));
    }
}
