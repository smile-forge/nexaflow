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

    /// <summary>What it sets words in.</summary>
    public DocxTypesetting Types => types;

    /// <summary>The usual room either side of a cell's words, where its table says none: a little under a tenth of an inch.</summary>
    private const double UsualCellMargin = 5.4;

    /// <summary>
    /// Whether <paramref name="node"/> is a block that lays as something (<see cref="Lay"/>): a paragraph, a table, or what holds blocks of its own — told
    /// from what it is, before anything is laid.
    /// </summary>
    public static bool MayLay(ContentNode node) => node switch
    {
        DocxParagraph or DocxTable => true,
        DocxElement { Ignored: false, Space: DocxSpaces.W, Local: "sdt" or "customXml" or "ins" or "moveTo" or "del" or "moveFrom" } => true,
        _ => false,
    };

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
            {
                DocxArranged.Of(last.Tree)?.Arranges(placed.Tree);
                return (placed.Tree, last.Height);
            }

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
        var stacked = new List<DocxStackedBlock>();
        foreach (var child in blocks.Children)
        {
            if (Lay(child, inPart, width, place) is not { } laid) continue;
            build.Mount(new LayoutMount(laid.Tree), new LayoutPoint(0, y));
            stacked.Add(new DocxStackedBlock(y, 0, 0));
            y += laid.Height;
        }

        build.Covers(new LayoutRect(0, 0, width, y));
        build.Close();
        var tree = build.Seal();
        new DocxStack(stacked).Arranges(tree);
        return (tree, y);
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
    /// The lines of <paramref name="block"/>, a paragraph of the part named <paramref name="inPart"/>, set <paramref name="width"/> wide from
    /// <paramref name="resume"/> in the room <paramref name="room"/> leaves each — what floats beside it on its page keeping text off — with where each
    /// starts, so a page it runs onto can set what follows in its own room. Laid from what the block was laid from, so each line is put down through
    /// the block as its own lines are. Null where the block is no paragraph, or cannot be set: it is put down as it was laid.
    /// </summary>
    public DocxSetLines? LinesAround(DocxFlowBlock block, string inPart, double width, IDocxLineRoom? room, DocxResume resume) =>
        this.LinesAround(block.LaidFrom, inPart, width, room, resume);

    /// <summary>
    /// The lines of <paramref name="part"/>, a paragraph of the part named <paramref name="inPart"/>, set <paramref name="width"/> wide from
    /// <paramref name="resume"/> in the room <paramref name="room"/> leaves each, or as wide as it is where there is no room to ask. Null where it is no
    /// paragraph, or cannot be set.
    /// </summary>
    public DocxSetLines? LinesAround(ContentPart part, string inPart, double width, IDocxLineRoom? room, DocxResume resume)
    {
        if (part.Node is not DocxParagraph node) return null;

        try
        {
            var behind = DocxColours.Shaded(node.Look.Shade, types.Facts.Theme, 0xFF000000);
            var set = _lines.Set(part, node, DocxInlines.Of(part, node, types.Facts, inPart, objects, null), width, behind, room, resume);
            var lines = new List<(LayoutMount Line, double Top, double Height, string? Breaks)>(set.Count);
            var resumes = new List<DocxResume>(set.Count);
            var reaches = new List<double>(set.Count);
            var top = 0.0;
            foreach (var line in set)
            {
                lines.Add((new LayoutMount(line.Tree), top, line.Height, line.Breaks));
                resumes.Add(line.Resume);
                reaches.Add(line.Reach);
                top += line.Height;
            }

            return new DocxSetLines(lines, resumes, reaches);
        }
        catch (Exception error) when (asWritten is not null && error is not (OutOfMemoryException or OperationCanceledException))
        {
            return null;
        }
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

    /// <summary>
    /// <paramref name="paragraph"/>, the tree <paramref name="part"/> was laid as, with its lines drawn where Word draws those of a paragraph put down at
    /// <paramref name="place"/> (<see cref="DocxParagraphPlace"/>) — for a story put together block by block rather than line by line. A tree holding
    /// anything but lines is as it was laid.
    /// </summary>
    public LayoutTree Stood(ContentPart part, LayoutTree paragraph, DocxParagraphPlace place)
    {
        var lines = Lines(paragraph);
        if (lines.Count != paragraph.Count - 1) return paragraph;

        var build = new LayoutBuilder(Medium);
        build.Open(DocxPieceKinds.Paragraph, part, stops: LayoutStops.None);
        var top = place.Top + place.Before;
        for (var at = 0; at < lines.Count; at++)
        {
            var (line, down, height, _) = lines[at];
            build.Mount(line, new LayoutPoint(0, place.Stood(line.Tree, top + down, height, first: at == 0, last: at == lines.Count - 1) - top));
        }

        build.Covers(paragraph.Piece(0).Box);
        build.Close();
        return build.Seal();
    }

    /// <summary>
    /// <paramref name="tree"/>, one of those this lays, with what it holds drawn where Word draws it when it is put down at <paramref name="at"/> on its page:
    /// each paragraph's lines, each table's rows, and what stands in them, however deep. A tree arranging nothing (<see cref="DocxArranged"/>) is as it was laid.
    /// </summary>
    public LayoutTree Stood(LayoutTree tree, LayoutPoint at) => DocxArranged.Of(tree) switch
    {
        DocxStack stack => this.Restacked(tree, stack, at),
        DocxRowsStacked rows when tree.Root.Part is ContentPart table => this.Drawn(table, rows.Laid, rows.Room, at),
        _ => tree,
    };

    /// <summary><paramref name="tree"/>, blocks laid one under another as <paramref name="stack"/> says, each stood where it falls with the stack put down at <paramref name="at"/>.</summary>
    private LayoutTree Restacked(LayoutTree tree, DocxStack stack, LayoutPoint at)
    {
        var build = new LayoutBuilder(Medium);
        build.Open(tree.KindOf(0), tree.Root.Part, stops: LayoutStops.None);

        var next = 0;
        for (var piece = 0; piece < tree.Count; piece++)
        {
            if (tree.MountOf(piece) is not { } mount) continue;

            var (block, offset) = (stack.Blocks[next++], tree.Piece(piece).Offset);
            var place = new DocxParagraphPlace(at.Y + block.Top, block.Before, block.After);
            var stood = mount.Tree.Root.Part is ContentPart { Node: DocxParagraph } paragraph
                ? this.Stood(paragraph, mount.Tree, place)
                : this.Stood(mount.Tree, new LayoutPoint(at.X + offset.X, at.Y + offset.Y));

            build.Mount(ReferenceEquals(stood, mount.Tree) ? mount : new LayoutMount(mount, stood), new LayoutPoint(offset.X, offset.Y));
        }

        build.Covers(tree.Piece(0).Box);
        build.Close();
        return build.Seal();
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
    internal sealed record LaidCell(ContentPart Part, DocxCell Node, double X, double Width, double Height, int Row, int Down, KeptLaying? Kept, LayoutTree? Laid)
    {
        /// <summary>
        /// What it holds, to put down in its row: the tree it was laid as, drawn as <paramref name="stood"/> draws it where it falls, each part it names found
        /// in the cell as it now reads when asked after.
        /// </summary>
        public LayoutMount Content(Func<LayoutTree, LayoutTree> stood) => Kept is { } kept
            ? ReferenceEquals(kept.Part, Part) ? new LayoutMount(stood(kept.Tree)) : new LayoutMount(stood(kept.Tree), kept.Part, Part)
            : new LayoutMount(stood(Laid!));

        /// <summary>What it holds, as one thing to tell apart: the same where the cell was not laid again.</summary>
        public object Holds => (object?)Kept ?? Laid!;
    }

    /// <summary>What a cell was laid as, at each width and place it was laid at, and the narrowest it can be set: kept by the cell itself.</summary>
    private sealed class CellLayings
    {
        public Dictionary<(double Width, DocxPlace? Place), KeptLaying> Laid { get; } = [];

        public double? Narrowest { get; set; }
    }

    /// <summary>A row as it was laid, and everything its drawing turned on besides what it holds.</summary>
    private sealed record RowLaying(DocxRowDrawing Drawing, RowShape Shape);

    /// <summary>
    /// Everything a row's drawing turns on besides the row itself: where the table's columns run; how tall it is and every row its cells reach down over;
    /// what each cell holds; where on the page it stands, and how the document is set.
    /// </summary>
    private sealed record RowShape(double[] Begins, double X0, double[] Heights, object[] Holds, DocxPlace? Place, bool ReadOnly, DocxFacts Facts)
    {
        public bool Same(RowShape other)
        {
            if (X0 != other.X0 || ReadOnly != other.ReadOnly || !ReferenceEquals(Facts, other.Facts) || !Equals(Place, other.Place)) return false;
            if (!Begins.AsSpan().SequenceEqual(other.Begins) || !Heights.AsSpan().SequenceEqual(other.Heights) || Holds.Length != other.Holds.Length) return false;

            for (var at = 0; at < Holds.Length; at++)
                if (!ReferenceEquals(Holds[at], other.Holds[at])) return false;

            return true;
        }
    }

    private (LayoutTree, double) Table(ContentPart part, DocxTable node, string inPart, double room, DocxPlace? place)
    {
        var laid = this.TableLaid(part, node, inPart, room, place);
        var tree = this.Drawn(part, laid, room, default);
        new DocxRowsStacked(laid, room).Arranges(tree);
        return (tree, laid.Height);
    }

    /// <summary>
    /// <paramref name="part"/>, a table, laid <paramref name="room"/> wide as its rows: kept by the table where the document keeps its builder's work,
    /// so the very table is found as it was laid; and where it stands for <paramref name="was"/> changed only within its rows as <paramref name="within"/>
    /// says, followed from how that was laid (<see cref="Followed"/>) — each row written in laid again, every other as it was. Laid whole otherwise.
    /// </summary>
    public DocxTableLaid TableLaid(ContentPart part, DocxTable node, string inPart, double room, DocxPlace? place,
                                   ContentNode? was = null, IReadOnlyList<ChildChange>? within = null)
    {
        var layings = memory?.Recalled<TableLayings>(typeof(TableLayings), node);
        if (layings is not null && layings.Laid.TryGetValue((room, place), out var same) && same.ReadOnly == readOnly) return same;

        var laid = (was is not null && within is not null ? this.Followed(part, node, was, within, inPart, room, place) : null)
                   ?? this.Whole(part, node, inPart, room, place);

        if (memory is not null)
        {
            if (layings is null) memory.Keep(typeof(TableLayings), node, layings = new TableLayings());
            layings.Laid[(room, place)] = laid;
        }

        return laid;
    }

    /// <summary><paramref name="node"/> as it was laid last at <paramref name="room"/> and <paramref name="place"/> — the very table, kept by it — or null.</summary>
    public DocxTableLaid? TableKept(DocxTable node, double room, DocxPlace? place) =>
        memory?.Recalled<TableLayings>(typeof(TableLayings), node) is { } layings && layings.Laid.TryGetValue((room, place), out var same) && same.ReadOnly == readOnly
            ? same
            : null;

    /// <summary>What a table was laid as, at each room and place it was laid at: kept by the table itself.</summary>
    private sealed class TableLayings
    {
        public Dictionary<(double Room, DocxPlace? Place), DocxTableLaid> Laid { get; } = [];
    }

    /// <summary>
    /// The table laid as its rows, drawn as one tree put down at <paramref name="at"/> on its page: each row put down under the one before, counted from the
    /// whole pixel the table starts on, for the reading <paramref name="part"/> is in.
    /// </summary>
    private LayoutTree Drawn(ContentPart part, DocxTableLaid laid, double room, LayoutPoint at)
    {
        var build = new LayoutBuilder(Medium);
        build.Open(DocxPieceKinds.Table, part, stops: LayoutStops.None);

        var y = DocxStanding.Whole(at.Y) - at.Y;
        foreach (var row in laid.Rows)
        {
            build.Mount(row.MountIn(part, this.Stood(row, new LayoutPoint(at.X, at.Y + y))), new LayoutPoint(0, y));
            y += row.Height;
        }

        build.Covers(new LayoutRect(0, 0, room, laid.Height));
        build.Close();
        return build.Seal();
    }

    /// <summary><paramref name="row"/> drawn where it is put down at <paramref name="at"/> on its page.</summary>
    public LayoutTree Stood(DocxRowLaid row, LayoutPoint at) => row.Drawing.At(at, new DocxRowDrawer(this).Drawn);

    /// <summary>The table laid from nothing: its columns fitted, every cell laid — or found as kept by the cell — and every row drawn or found as kept by the row.</summary>
    private DocxTableLaid Whole(ContentPart part, DocxTable node, string inPart, double room, DocxPlace? place)
    {
        var look = node.Look;
        var rows = part.Children.SelectMany(Rows).ToList();
        var hanging = this.Hanging(part, rows);
        var (columns, least) = Columns(part, node, room, hanging, inPart);
        var tableWidth = columns.Sum();

        var indent = look.Indent?.Within(room) is { } written ? DocxUnits.Dip(written) : 0;
        // Where the table stands from its leading edge — the right, for a table set right to left, its first column standing there.
        var rightToLeft = look.RightToLeft == true;
        var overhang = this.Overhang(rows, hanging.Before);
        var x0 = look.Justification switch
        {
            "center" => (room - tableWidth) / 2,
            "right" or "end" => room - tableWidth,
            _ => indent + overhang,
        };
        if (rightToLeft) x0 = room - tableWidth - x0;

        var begins = Begins(columns);
        var cells = new List<List<LaidCell>>(rows.Count);

        for (var r = 0; r < rows.Count; r++)
        {
            var laid = new List<LaidCell>();
            foreach (var cell in rows[r].Children.SelectMany(Cells))
            {
                if (cell.Node is not DocxCell cellNode || cellNode.Down == 0) continue;
                laid.Add(this.Placed(cell, cellNode, begins, x0, tableWidth, rightToLeft, r, inPart, place));
            }

            cells.Add(laid);
        }

        // How tall each row is: as tall as its tallest cell — merged cells shared over the rows they reach — and as its height says.
        var heights = new double[rows.Count];
        for (var r = 0; r < rows.Count; r++) heights[r] = this.Tall((DocxRow)rows[r].Node, cells[r]);

        for (var r = 0; r < rows.Count; r++)
            foreach (var cell in cells[r].Where(cell => cell.Down > 1))
            {
                var reach = Math.Min(rows.Count, r + cell.Down);
                var spanned = heights[r..reach].Sum();
                var needed = cell.Height + Vertical(cell.Node) + DocxUnits.Dip(((DocxRow)rows[r].Node).Rule);
                if (needed > spanned) heights[reach - 1] += needed - spanned;
            }

        var height = 0.0;
        var laidRows = new DocxRowLaid[rows.Count];
        var direct = true;
        for (var r = 0; r < rows.Count; r++)
        {
            var drawing = this.RowAt(rows[r], cells[r], heights, r, begins, x0, place);
            var from = drawing.Row;
            var at = ReferenceEquals(rows[r].Parent, part) ? rows[r].Order : -1;
            direct &= at >= 0;
            laidRows[r] = new DocxRowLaid(at, from, TableHolding(from), cells[r], heights[r] + DocxUnits.Dip(((DocxRow)rows[r].Node).Under), drawing);
            height += laidRows[r].Height;
        }

        return new DocxTableLaid(columns, least, x0, rightToLeft ? overhang : indent + overhang, tableWidth, laidRows, height, readOnly, direct);
    }

    /// <summary>
    /// How much of <paramref name="table"/> hangs outside the room it stands in, before it and after: the margins of its first row's first and last cells,
    /// as Word lays one in a document set for a version before 2013 — but for one standing in another's cell, and any set for a later version.
    /// </summary>
    private (double Before, double After) Hanging(ContentPart table, List<ContentPart> rows)
    {
        if (types.Facts.Settings.CompatibilityMode >= 15 || rows.Count == 0) return default;

        for (var holder = table.Parent; holder is not null; holder = holder.Parent)
            if (holder.Node is DocxCell) return default;

        var cells = Held(rows[0]).ToList();
        return cells.Count == 0 ? default : (Margins(cells[0]).Start, Margins(cells[^1]).End);
    }

    /// <summary>
    /// How far past its indent a table that stands on its leading edge starts, <paramref name="hanging"/> being what hangs before it (<see cref="Hanging"/>).
    /// Word measures the indent to the words of the first column where the table's margins hang, and to the outside of the table's border in a document set
    /// for a later version than those.
    /// </summary>
    private double Overhang(List<ContentPart> rows, double hanging)
    {
        if (types.Facts.Settings.CompatibilityMode < 15) return -hanging;

        return DocxUnits.Dip((rows.Count == 0 ? null : Held(rows[0]).FirstOrDefault())?.Edges.Start?.Across ?? 0) / 2;
    }

    /// <summary>The cells <paramref name="row"/> holds.</summary>
    private static IEnumerable<DocxCell> Held(ContentPart row) => row.Children.SelectMany(Cells).Select(cell => cell.Node).OfType<DocxCell>();

    /// <summary>Where each grid column begins from the table's leading edge, and where the last ends.</summary>
    private static double[] Begins(double[] columns)
    {
        var begins = new double[columns.Length + 1];
        for (var column = 0; column < columns.Length; column++) begins[column + 1] = begins[column] + columns[column];
        return begins;
    }

    /// <summary><paramref name="cell"/> laid where its grid columns stand, its content found as kept by the cell where it can be.</summary>
    private LaidCell Placed(ContentPart cell, DocxCell node, double[] begins, double x0, double tableWidth, bool rightToLeft, int row, string inPart, DocxPlace? place)
    {
        var columns = begins.Length - 1;
        var before = begins[Math.Min(node.Column, columns)];
        var width = begins[Math.Min(node.Column + node.Span, columns)] - before;
        var x = x0 + (rightToLeft ? tableWidth - before - width : before);
        var (start, end) = Margins(node);
        return this.Cell(cell, node, x, width, Math.Max(width - start - end, 4), row, inPart, place);
    }

    /// <summary>
    /// How tall a row is: as tall as its tallest cell that reaches no row below, or as its height says it is at least between its cells' margins, with the
    /// rule along its top over that — or, where its height is exact, that and nothing more.
    /// </summary>
    private double Tall(DocxRow row, IReadOnlyList<LaidCell> cells)
    {
        var asked = DocxUnits.Dip(row.Look.Height ?? 0);
        if (row.Look.HeightRule == "exact" && asked > 0) return asked;

        // What it asks for at least is the room between its cells' margins.
        var tall = asked;
        foreach (var cell in cells)
            tall = Math.Max(tall, Vertical(cell.Node) + (cell.Down == 1 ? Math.Max(cell.Height, asked) : asked));
        return DocxUnits.Dip(row.Rule) + (tall > 0 ? tall : DocxUnits.Dip(types.Facts.Styles.RunDefaults.Size ?? DocxTypesetting.UsualSize) * 1.2);
    }

    /// <summary>The part of the table holding <paramref name="row"/>, in the reading the row is in.</summary>
    private static ContentPart TableHolding(ContentPart row)
    {
        var holder = row.Parent;
        while (holder is not null && holder.Node is not DocxTable) holder = holder.Parent;
        return holder ?? row;
    }

    /// <summary>
    /// <paramref name="part"/>, a table standing for <paramref name="was"/> changed only within rows standing among its own children as
    /// <paramref name="within"/> says, laid from how <paramref name="was"/> was laid at the same room: each such row laid again in the columns the
    /// table was laid in, and every other row as it was laid — the rows after one that grew standing lower by as much. Null where it cannot be
    /// followed: it was not laid at that room, what it says of itself changed, a row held by something inside it, put in or taken out, a cell of
    /// a row written in standing elsewhere in the grid than it did or merged with a row above or below, a column it would now fit otherwise, or
    /// a row's borders that the row below draws against changed.
    /// </summary>
    private DocxTableLaid? Followed(ContentPart part, DocxTable node, ContentNode was, IReadOnlyList<ChildChange> within, string inPart, double room, DocxPlace? place)
    {
        if (memory?.Recalled<TableLayings>(typeof(TableLayings), was) is not { } layings || !layings.Laid.TryGetValue((room, place), out var before)
            || !before.Direct || before.ReadOnly != readOnly || was is not DocxTable stood || !Equals(stood.Look, node.Look) || !stood.Grid.SequenceEqual(node.Grid))
            return null;

        var fits = node.Look.Layout != "fixed";
        var rightToLeft = node.Look.RightToLeft == true;
        var begins = Begins(before.Columns);
        var rows = before.Rows.ToArray();
        var height = before.Height;

        foreach (var change in within)
        {
            if (change.Within is null || RowStanding(rows, change.At) is not { } r) return null;
            if (part.ChildAt(change.At) is not { Node: DocxRow rowNode } row) return null;

            var cells = new List<LaidCell>(rows[r].Cells.Count);
            foreach (var cell in row.Children)
            {
                if (cell.Node is DocxElement { Local: "sdt" or "customXml" }) return null;
                if (cell.Node is not DocxCell held) continue;

                // Where it stands in the grid, merged with none, as the cell that stood there did — and as wide as its column lets it be.
                if (cells.Count >= rows[r].Cells.Count || rows[r].Cells[cells.Count] is not { } then || held.Down != 1 || then.Down != 1
                    || held.Column != then.Node.Column || held.Span != then.Node.Span || !held.Edges.Equals(then.Node.Edges)) return null;

                var laid = this.Placed(cell, held, begins, before.X0, before.TableWidth, rightToLeft, r, inPart, place);
                if (fits && held.Span == 1 && !this.FitsAsBefore(cell, held, then, before.Least, inPart)) return null;

                cells.Add(laid);
            }

            if (cells.Count != rows[r].Cells.Count) return null;

            var tall = this.Tall(rowNode, cells);
            rows[r] = new DocxRowLaid(change.At, row, part, cells, tall + DocxUnits.Dip(rowNode.Under), this.Drawing(row, cells, [tall], 0, begins, before.X0));
            height += rows[r].Height - before.Rows[r].Height;
        }

        return before with { Rows = rows, Height = height };
    }

    /// <summary>
    /// Whether <paramref name="cell"/>, standing where <paramref name="was"/> stood, leaves its column fitted as the column was: its widest word no
    /// wider than the narrowest the column can be, and, where the cell that stood there was what set that, no narrower either.
    /// </summary>
    private bool FitsAsBefore(ContentPart cell, DocxCell node, LaidCell was, double[] least, string inPart)
    {
        if (node.Column >= least.Length) return true;

        var (start, end) = Margins(node);
        var now = this.NarrowestKept(cell, node, inPart) + start + end;
        if (now > least[node.Column] + 0.01) return false;

        var (wasStart, wasEnd) = Margins(was.Node);
        var then = (memory?.Recalled<CellLayings>(typeof(CellLayings), was.Node)?.Narrowest ?? double.PositiveInfinity) + wasStart + wasEnd;
        return !(then >= least[node.Column] - 0.01 && now < then - 0.01);
    }

    /// <summary>Where the row standing at <paramref name="at"/> among its table's children comes among <paramref name="rows"/>, or null where none stands there.</summary>
    private static int? RowStanding(DocxRowLaid[] rows, int at)
    {
        var (low, high) = (0, rows.Length - 1);
        while (low <= high)
        {
            var middle = (low + high) / 2;
            if (rows[middle].At == at) return middle;
            if (rows[middle].At < at) low = middle + 1;
            else high = middle - 1;
        }

        return null;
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
    /// Row <paramref name="r"/>, to put down in its table: as it was laid where it stands as it stood — the same row, its cells holding what they held, set
    /// the same way (<see cref="RowShape"/>) — else laid again, and kept by the row.
    /// </summary>
    private DocxRowDrawing RowAt(ContentPart row, List<LaidCell> cells, double[] heights, int r, double[] begins, double x0, DocxPlace? place)
    {
        if (memory is null) return this.Drawing(row, cells, heights, r, begins, x0);

        var reach = 1;
        foreach (var cell in cells) reach = Math.Max(reach, cell.Down);

        var shape = new RowShape(begins, x0, heights[r..Math.Min(heights.Length, r + reach)], [.. cells.Select(cell => cell.Holds)], place, readOnly, types.Facts);
        if (memory.Recalled<RowLaying>(typeof(RowLaying), row.Node) is { } kept && kept.Shape.Same(shape)) return kept.Drawing;

        var drawing = this.Drawing(row, cells, heights, r, begins, x0);
        memory.Keep(typeof(RowLaying), row.Node, new RowLaying(drawing, shape));
        return drawing;
    }

    /// <summary><paramref name="row"/> settled but for where on a page it falls, row <paramref name="r"/> of rows as tall as <paramref name="heights"/> — and drawn once, where a page's pixels start.</summary>
    private DocxRowDrawing Drawing(ContentPart row, List<LaidCell> cells, double[] heights, int r, double[] begins, double x0)
    {
        var tall = new double[cells.Count];
        for (var at = 0; at < tall.Length; at++)
            for (var spanned = r; spanned < Math.Min(heights.Length, r + cells[at].Down); spanned++) tall[at] += heights[spanned];

        var drawing = new DocxRowDrawing(row, cells, heights[r], tall, begins, x0);
        drawing.At(default, new DocxRowDrawer(this).Drawn);
        return drawing;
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


    /// <summary>The widths of the table's grid's columns, and the narrowest each can be where the table fits them to what they hold — none, fixed.</summary>
    private (double[] Columns, double[] Least) Columns(ContentPart part, DocxTable node, double room, (double Before, double After) hanging, string inPart)
    {
        // In a document set for a version before 2013 the first and last columns' margins hang outside the room, so a table filling it is as much wider.
        room += hanging.Before + hanging.After;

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
        // grid says, and the whole brought within the most it may be by giving up what each column has beyond that.
        var fits = node.Look.Layout != "fixed";
        var least = fits ? Least(part, grid.Length, inPart) : new double[grid.Length];
        if (fits)
            for (var column = 0; column < grid.Length; column++)
                grid[column] = Math.Max(grid[column], least[column]);

        // One that says how wide it is is brought within that, though it be wider than the room.
        var most = node.Look.Width is { Kind: "dxa" } said ? Math.Max(room, DocxUnits.Dip(said.Within(0) ?? 0)) : room;
        var total = grid.Sum();
        if (fits && total > most + 1 && total > 0)
        {
            var spare = 0.0;
            for (var column = 0; column < grid.Length; column++) spare += grid[column] - least[column];

            var over = total - most;
            grid = spare > over
                ? [.. grid.Select((column, at) => column - ((column - least[at]) * over / spare))]
                : least;
            total = grid.Sum();
        }

        if (node.Look.Width is { Kind: "pct" } percent && percent.Within(room) is { } wanted && Math.Abs(wanted - total) > 1 && total > 0)
            grid = [.. grid.Select(column => column * wanted / total)];

        return (grid, least);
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
    internal static (double Start, double End) Margins(DocxCell cell)
    {
        var margins = cell.Look.Margins?.Over(cell.Table.CellMargins) ?? cell.Table.CellMargins;
        return (DocxUnits.Dip(margins?.Start?.Within(0) ?? UsualCellMargin), DocxUnits.Dip(margins?.End?.Within(0) ?? UsualCellMargin));
    }

    /// <summary>The room a cell leaves above and below its words, together.</summary>
    internal static double Vertical(DocxCell cell)
    {
        var margins = cell.Look.Margins?.Over(cell.Table.CellMargins) ?? cell.Table.CellMargins;
        return DocxUnits.Dip((margins?.Top?.Within(0) ?? 0) + (margins?.Bottom?.Within(0) ?? 0));
    }

    /// <summary>The room a cell leaves above its words.</summary>
    internal static double TopMargin(DocxCell cell) => DocxUnits.Dip((cell.Look.Margins?.Over(cell.Table.CellMargins) ?? cell.Table.CellMargins)?.Top?.Within(0) ?? 0);

    /// <summary>What a cell holds, laid one block under another — the spacing between its paragraphs as the paging would give it.</summary>
    public (LayoutTree Tree, double Height) Stacked(ContentPart cell, string inPart, double width, DocxPlace? place)
    {
        var build = new LayoutBuilder(Medium);
        build.Open(DocxPieceKinds.Paragraph, cell, stops: LayoutStops.None);

        var y = 0.0;
        var stacked = new List<DocxStackedBlock>();
        DocxParagraph? above = null;
        var blocks = cell.Children.Where(child => child.Node is DocxParagraph or DocxTable or DocxElement { Local: "sdt" or "customXml" }).ToList();
        for (var at = 0; at < blocks.Count; at++)
        {
            var block = blocks[at];
            if (Lay(block, inPart, width, place) is not { } laid) continue;

            if (block.Node is DocxParagraph paragraph)
            {
                var (top, before) = (y, DocxPaging.Before(paragraph, above, first: above is null, types.Facts.Settings));
                var after = DocxPaging.After(paragraph, at + 1 < blocks.Count ? blocks[at + 1].Node as DocxParagraph : null);
                build.Mount(new LayoutMount(laid.Tree), new LayoutPoint(0, top + before));
                stacked.Add(new DocxStackedBlock(top, before, after));

                // The last paragraph of a cell keeps its space after it, as Word lays a cell.
                y += before + laid.Height + after;
                above = paragraph;
                continue;
            }

            build.Mount(new LayoutMount(laid.Tree), new LayoutPoint(0, y));
            stacked.Add(new DocxStackedBlock(y, 0, 0));
            y += laid.Height;
            above = null;
        }

        build.Covers(new LayoutRect(0, 0, width, y));
        build.Close();
        var tree = build.Seal();
        new DocxStack(stacked).Arranges(tree);
        return (tree, y);
    }

    /// <summary>Draws <paramref name="border"/> from <paramref name="from"/> to <paramref name="to"/>, as its style draws it.</summary>
    public void Border(LayoutBuilder build, DocxBorder? border, LayoutPoint from, LayoutPoint to)
    {
        if (border is null || border.IsNone) return;

        var ink = types.Ink(types.Facts.Theme.Resolved(border.Color) ?? 0xFF000000);
        var width = Math.Max(DocxUnits.Dip(border.Width), 0.5);
        var line = Medium.Line(from, to);



        if (border.Style is "double" or "triple" or "thinThickSmallGap" or "thickThinSmallGap" or "thinThickThinSmallGap" or "thinThickMediumGap" or "thickThinMediumGap" or "thinThickLargeGap" or "thickThinLargeGap")
        {
            // Two rules, one either side of where the border runs, apart by their own width.
            var across = to.X == from.X ? new LayoutVector(width, 0) : new LayoutVector(0, width);
            build.Draw(new GeometryMark(Medium.Line(from - across, to - across), null, Medium.Stroke(ink, Math.Max(width / 2, 0.5))));
            build.Draw(new GeometryMark(Medium.Line(from + across, to + across), null, Medium.Stroke(ink, Math.Max(width / 2, 0.5))));
            if (border.Style == "triple") build.Draw(new GeometryMark(line, null, Medium.Stroke(ink, Math.Max(width / 2, 0.5))));
            return;
        }

        build.Draw(new GeometryMark(line, null, Medium.Stroke(ink, width, Dashes(border), Broken)));
    }

    /// <summary>The dashes and gaps <paramref name="border"/> is drawn in, in how thick it is — none for an unbroken one.</summary>
    internal static double[] Dashes(DocxBorder border) => border.Style switch
    {
        "dotted" => [1, 1],
        "dashed" => [4, 4],
        "dashSmallGap" => [4, 1],
        "dotDash" => [7, 3, 3, 3],
        "dotDotDash" => [7, 3, 3, 3, 3, 3],
        _ => [],
    };

    /// <summary>How a broken border's dashes end: flat, each as long as it says, so the gap of a dotted one is a gap.</summary>
    internal static readonly StrokeEnds Broken = new() { DashCap = StrokeCap.Flat };
}
