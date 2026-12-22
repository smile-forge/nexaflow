using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Docx;

/// <summary>A paragraph (<c>w:p</c>) and how it comes out: what it is set in, its mark's look, its list's label, and the section it ends.</summary>
internal sealed partial class DocxParagraph : DocxElement
{
    public DocxParagraph(DocxElement element, DocxParagraphLook look, DocxRunLook mark, DocxListLabel? label, DocxSection? section)
        : base(element)
    {
        Look = look;
        Mark = mark;
        Label = label;
        Section = section;
    }

    public DocxParagraphLook Look { get; }

    /// <summary>How its mark — what ends it, and what its height comes to where it holds nothing — is set.</summary>
    public DocxRunLook Mark { get; }

    /// <summary>The label it is set with as an item of a list, or null.</summary>
    public DocxListLabel? Label { get; }

    /// <summary>The section it is the last paragraph of, where it ends one — the rest of the document's sections end at the body's end.</summary>
    public DocxSection? Section { get; }

    protected override ContentNode Reshaped(ContentNode shape) =>
        new DocxParagraph(new DocxElement(shape, Space, Local, Attributes, Ignored), Look, Mark, Label, Section);
}

/// <summary>The label of a list's item: what it says, how it is set, and what stands between it and the item's text.</summary>
/// <param name="Suffix"><c>tab</c>, <c>space</c> or <c>nothing</c>.</param>
/// <param name="Justification">How it stands against where the item's first line starts: <c>left</c>, <c>center</c>, <c>right</c>.</param>
/// <param name="Picture">The picture a picture bullet is drawn as, by the part it is in — or null.</param>
internal sealed record DocxListLabel(string Text, DocxRunLook Look, string Suffix, string Justification, int Level, int List, string? Picture);

/// <summary>A run (<c>w:r</c>): characters set one way, what that way comes to, and what it is to the field it stands in, where it stands in one.</summary>
internal sealed class DocxRun : DocxElement
{
    public DocxRun(DocxElement element, DocxRunLook look, DocxFieldUse? field = null) : base(element)
    {
        Look = look;
        Field = field;
    }

    public DocxRunLook Look { get; }

    /// <summary>What it is to the field it stands in (<see cref="DocxFields"/>), or null for a run in none.</summary>
    public DocxFieldUse? Field { get; }

    /// <summary>The same run, standing in a field as <paramref name="use"/> says.</summary>
    public DocxRun InField(DocxFieldUse use) => new(this, Look, use);

    protected override ContentNode Reshaped(ContentNode shape) => new DocxRun(new DocxElement(shape, Space, Local, Attributes, Ignored), Look, Field);
}

/// <summary>A table (<c>w:tbl</c>): what it is set in, its grid's columns in points, and how many of its rows head every page it runs onto.</summary>
internal sealed class DocxTable : DocxElement
{
    public DocxTable(DocxElement element, DocxTableLook look, IReadOnlyList<double> grid, int headerRows) : base(element)
    {
        Look = look;
        Grid = grid;
        HeaderRows = headerRows;
    }

    public DocxTableLook Look { get; }

    public IReadOnlyList<double> Grid { get; }

    public int HeaderRows { get; }

    protected override ContentNode Reshaped(ContentNode shape) =>
        new DocxTable(new DocxElement(shape, Space, Local, Attributes, Ignored), Look, Grid, HeaderRows);
}

/// <summary>
/// A table's row (<c>w:tr</c>): what it is set in, which row of its table it is, and how thick the rules along its top and under it are, in points —
/// under the last alone, every other's foot being the next one's top.
/// </summary>
internal sealed class DocxRow : DocxElement
{
    public DocxRow(DocxElement element, DocxRowLook look, int index, double rule = 0, double under = 0) : base(element)
    {
        Look = look;
        Index = index;
        Rule = rule;
        Under = under;
    }

    public DocxRowLook Look { get; }

    public int Index { get; }

    /// <summary>How thick the thickest border its cells draw along their tops is (<see cref="DocxTableEdges.Rule"/>), in points.</summary>
    public double Rule { get; }

    /// <summary>How thick the thickest border along the table's foot is (<see cref="DocxTableEdges.Under"/>), in points: none but under the last row.</summary>
    public double Under { get; }

    protected override ContentNode Reshaped(ContentNode shape) => new DocxRow(new DocxElement(shape, Space, Local, Attributes, Ignored), Look, Index, Rule, Under);
}

/// <summary>
/// A table's cell (<c>w:tc</c>): what it is set in — its table's style for where it stands, under its own — the grid column it starts in
/// and how many it spans, how many rows it reaches down where it starts a merge; none where a cell above is merged over it — and the borders it draws.
/// </summary>
internal sealed class DocxCell : DocxElement
{
    public DocxCell(DocxElement element, DocxCellLook look, DocxTableLook table, int row, int column, int span, int down, DocxCellEdges? edges = null) : base(element)
    {
        Look = look;
        Table = table;
        Row = row;
        Column = column;
        Span = span;
        Down = down;
        Edges = edges ?? DocxCellEdges.None;
    }

    public DocxCellLook Look { get; }

    /// <summary>What its table is set in where it stands — its borders and margins, its style's condition for this cell over it.</summary>
    public DocxTableLook Table { get; }

    public int Row { get; }

    public int Column { get; }

    public int Span { get; }

    /// <summary>How many rows it reaches down: one for a cell merged with none, more where it starts a merge, none where it is merged into the one above.</summary>
    public int Down { get; }

    /// <summary>The borders it draws, settled with the cells round it (<see cref="DocxTableEdges"/>).</summary>
    public DocxCellEdges Edges { get; }

    /// <summary>The same cell, drawing <paramref name="edges"/>.</summary>
    public DocxCell Edged(DocxCellEdges edges) => new(this, Look, Table, Row, Column, Span, Down, edges);

    protected override ContentNode Reshaped(ContentNode shape) =>
        new DocxCell(new DocxElement(shape, Space, Local, Attributes, Ignored), Look, Table, Row, Column, Span, Down, Edges);
}

/// <summary>A section's properties (<c>w:sectPr</c>), read.</summary>
internal sealed class DocxSectionElement : DocxElement
{
    public DocxSectionElement(DocxElement element, DocxSection section) : base(element) => Section = section;

    public DocxSection Section { get; }

    protected override ContentNode Reshaped(ContentNode shape) =>
        new DocxSectionElement(new DocxElement(shape, Space, Local, Attributes, Ignored), Section);
}

/// <summary>
/// What every paragraph, run, table and section of a document comes to (<see cref="DocxStyles"/>): each made the document's own node
/// carrying it — and each item of a list its label, counted through its story as Word counts it.
/// </summary>
internal sealed class DocxFormatting(StageMemory? memory = null) : IAstStage
{
    public static DocxFormatting Instance { get; } = new();

    public string Name => "docx:formatting";

    /// <summary>Where something stands while the walk goes down: in which table's style's condition, in which paragraph, counting which lists.</summary>
    /// <remarks>It carries where the document keeps its stages' work (<see cref="StageMemory"/>), so a block formatted before is found again.</remarks>
    private sealed record Place(DocxFacts Facts, DocxCounters Counters, DocxStyleCondition? Table, string? ParagraphStyle, bool InParagraph, StageMemory? Memory);

    public ContentNode Run(ContentNode tree)
    {
        if (tree is not DocxDocument document) return tree;

        var facts = document.Facts;
        var parts = document.Children;
        ContentNode[]? made = null;

        for (var at = 0; at < parts.Count; at++)
        {
            var part = parts[at];
            if (DocxParts.Root(part) is not { Space: DocxSpaces.W } root || !Stories.Contains(root.Local)) continue;

            // A story counts its lists from its start, so a part worked over with the same facts comes to what it came to.
            var walked = DocxKeeping.Part(memory, typeof(DocxFormatting), part, facts,
                                          () => Walked(part, new Place(facts, new DocxCounters(facts.Numbering), null, null, false, memory)));
            if (ReferenceEquals(walked, part)) continue;

            made ??= [.. parts];
            made[at] = walked;
        }

        return made is null ? tree : document.With(made);
    }

    /// <summary>
    /// The document formatted, told what changed in it since the document it formatted last: each story the change reached followed down to the
    /// blocks and rows it reached, and every other as it was formatted — while the document's facts are the very facts they were.
    /// </summary>
    public StagedTree Run(ContentNode tree, SyntaxChange? change)
    {
        if (memory is null || tree is not DocxDocument document) return new StagedTree(this.Run(tree), null);

        return memory.Staged(typeof(DocxFormatting), tree, change, this.Run, (was, made) =>
        {
            if (was is not DocxDocument before || !ReferenceEquals(before.Facts, document.Facts)) return null;

            var facts = document.Facts;
            var parts = SyntaxChange.Followed(document.Children, was.Children, made.Children, change!.Children, (_, part, stood, _, within) =>
            {
                if (DocxParts.Root(part) is not { Space: DocxSpaces.W } root || !Stories.Contains(root.Local)) return part;

                Place Story() => new(facts, new DocxCounters(facts.Numbering), null, null, false, memory);
                return DocxKeeping.Followed(memory, typeof(DocxFormatting), part, stood, within, facts,
                                            formatted => Followed(part, stood!, formatted, within!, Story()), () => Walked(part, Story()));
            });

            return parts is { } followedParts ? new StagedTree(document.With(followedParts), change.From(made)) : null;
        });
    }

    /// <summary>The roots of the parts that hold text: the document, its headers and footers, its notes, its comments, its glossary.</summary>
    private static readonly HashSet<string> Stories = new(StringComparer.Ordinal)
    {
        "document", "hdr", "ftr", "footnotes", "endnotes", "comments", "glossaryDocument",
    };

    private static ContentNode Walked(ContentNode node, Place place)
    {
        if (node is DocxElement { Ignored: false, Space: DocxSpaces.W } element)
            switch (element.Local)
            {
                case "p" when element is not DocxParagraph: return Paragraph(element, place);
                case "r" when place.InParagraph && element is not DocxRun: return Run(element, place);
                case "tbl" when element is not DocxTable: return Table(element, place);
                case "sectPr" when element is not DocxSectionElement: return new DocxSectionElement(element, DocxSection.Of(element));

                // A text box's story is a story of its own: it stands in no table and no paragraph of the text round it.
                case "txbxContent": return Children(element, place with { Table = null, ParagraphStyle = null, InParagraph = false });
            }

        return Children(node, place);
    }

    private static ContentNode Children(ContentNode node, Place place)
    {
        if (node.IsLeaf) return node;

        var children = node.Children;
        ContentNode[]? made = null;

        for (var at = 0; at < children.Count; at++)
        {
            var walked = children[at].IsOrigin && place.Memory is { } kept ? Kept(children[at], place, kept) : Walked(children[at], place);
            if (ReferenceEquals(walked, children[at])) continue;

            made ??= [.. children];
            made[at] = walked;
        }

        return made is null ? node : node.With(made);
    }

    /// <summary>
    /// A block of a body formatted where it stands — found again where the same block stands in the same place, after the same counts of every
    /// list, the counts then left as formatting it left them.
    /// </summary>
    private static ContentNode Kept(ContentNode block, Place place, StageMemory memory)
    {
        // The counts are held against what the block was formatted after where they stand — copied only to keep a block formatted now.
        if (memory.Recalled<FormattedAs>(typeof(DocxFormatting), block) is { } kept && ReferenceEquals(kept.Facts, place.Facts)
            && Equals(kept.Table, place.Table) && kept.ParagraphStyle == place.ParagraphStyle && kept.InParagraph == place.InParagraph
            && place.Counters.Stands(kept.Before))
        {
            place.Counters.Restore(kept.After);
            return kept.Made;
        }

        var before = place.Counters.Snapshot();
        var made = Walked(block, place);
        memory.Keep(typeof(DocxFormatting), block, new FormattedAs(place.Facts, place.Table, place.ParagraphStyle, place.InParagraph, before, place.Counters.Snapshot(), made));
        return made;
    }

    /// <summary>A block as formatted, and where it stood: the facts, the place in a table and a paragraph, the counts before it and after.</summary>
    private sealed record FormattedAs(DocxFacts Facts, DocxStyleCondition? Table, string? ParagraphStyle, bool InParagraph, DocxCounts Before, DocxCounts After, ContentNode Made);

    private static ContentNode Paragraph(DocxElement paragraph, Place place)
    {
        var styles = place.Facts.Styles;
        var properties = paragraph.Child(DocxSpaces.W, "pPr");
        var direct = DocxParagraphLook.Of(properties);

        // Which list it is an item of is said by what it is set in before the list's level is laid over it.
        var before = styles.Paragraph(direct, place.Table?.Paragraph, null);
        DocxListLevel? level = null;
        var list = before.NumberingId ?? 0;
        if (list != 0) level = place.Facts.Numbering.Level(list, Math.Clamp(before.NumberingLevel ?? 0, 0, 8));

        var look = level?.Paragraph is null ? before : styles.Paragraph(direct, place.Table?.Paragraph, level.Paragraph);
        var mark = styles.Run(DocxRunLook.Of(properties?.Child(DocxSpaces.W, "rPr")), look.Style, place.Table?.Run);

        // A label looks as the paragraph's mark does, with its level's own look laid over it.
        var label = level is null ? null : place.Counters.Counted(list, level, mark);
        var section = properties?.Child(DocxSpaces.W, "sectPr") is { } ends ? DocxSection.Of(ends) : null;

        var inside = (DocxElement)Children(paragraph, place with { ParagraphStyle = look.Style, InParagraph = true });
        return new DocxParagraph(inside, look, mark, label, section);
    }

    private static ContentNode Run(DocxElement run, Place place)
    {
        var look = place.Facts.Styles.Run(DocxRunLook.Of(run.Child(DocxSpaces.W, "rPr")), place.ParagraphStyle, place.Table?.Run);
        var inside = (DocxElement)Children(run, place);

        return new DocxRun(inside, look);
    }

    private static ContentNode Table(DocxElement table, Place place)
    {
        var set = SetOf(table, place);
        var look = set.Look;

        var grid = table.Child(DocxSpaces.W, "tblGrid")?.Elements(DocxSpaces.W, "gridCol")
                        .Select(column => DocxValues.Twips(column.Attribute(DocxSpaces.W, "w")) ?? 0).ToArray() ?? [];

        // The rows and their cells as written, through whatever holds them without being one.
        var rows = Rows(table).ToList();
        var headerRows = 0;
        while (headerRows < rows.Count && Heads(rows[headerRows])) headerRows++;

        var cells = rows.Select(row => Cells(row).ToList()).ToList();

        // Where each cell stands in the grid: after the columns its row leaves out first, and after the cells before it — read from the row as written,
        // and kept by it, so a table formatted again for one row reads the others' cells no more.
        var columns = new List<(int Column, int Span, string? Merge)[]>(rows.Count);
        for (var r = 0; r < rows.Count; r++)
            columns.Add(GridOf(rows[r], cells[r], place.Memory));

        var made = new Dictionary<DocxElement, ContentNode>(ReferenceEqualityComparer.Instance);
        for (var r = 0; r < rows.Count; r++)
        {
            // A row formatted where it stood before — the same row at the same place in a table set the same way, its cells where they were in
            // the grid, after the same counts — is the row it came to; so a letter typed in one row of a long table formats that row alone.
            var stands = new RowStands(place.Facts, set.Style, set.Conditions, set.Direct, r, rows.Count, cells[r].Count, headerRows, look.RowBand ?? 1,
                                       look.ColumnBand ?? 1, Placing(columns, r));
            if (place.Memory?.Recalled<RowAs>(typeof(RowAs), rows[r]) is { } kept && kept.Stands.Equals(stands) && place.Counters.Stands(kept.Before))
            {
                place.Counters.Restore(kept.After);
                made[rows[r]] = kept.Made;
                continue;
            }

            var countedBefore = place.Counters.Snapshot();
            made[rows[r]] = FormattedRow(rows[r], cells[r], stands, set, place);
            place.Memory?.Keep(typeof(RowAs), rows[r], new RowAs(stands, countedBefore, place.Counters.Snapshot(), made[rows[r]]));
        }

        // Which border each edge its cells share is drawn with turns on the cells either side of it, so it is settled once every row is formatted.
        var formatted = rows.Select(row => (DocxRow)made[row]).ToList();
        var held = formatted.Select(row => Cells(row).OfType<DocxCell>().ToList()).ToList();
        var edges = DocxTableEdges.Of(held);
        for (var r = 0; r < rows.Count; r++)
            made[rows[r]] = Edged(formatted[r], held[r], edges[r], r == rows.Count - 1 ? DocxTableEdges.Under(held, edges) : 0, place.Memory);

        return new DocxTable((DocxElement)Replaced(table, made), look, grid, headerRows);
    }

    /// <summary>
    /// <paramref name="row"/> as formatted, its <paramref name="cells"/> drawing <paramref name="edges"/>, one to each, and a rule <paramref name="under"/>
    /// points thick under it — kept by the row, so one whose edges come out as they did is the row it was, whatever changed in the rows round it.
    /// </summary>
    private static DocxRow Edged(DocxRow row, List<DocxCell> cells, DocxCellEdges[] edges, double under, StageMemory? memory)
    {
        if (memory?.Recalled<RowEdged>(typeof(RowEdged), row) is { } kept && kept.Made.Under == under && kept.Edges.AsSpan().SequenceEqual(edges)) return kept.Made;

        var drawing = new Dictionary<DocxElement, ContentNode>(ReferenceEqualityComparer.Instance);
        for (var at = 0; at < cells.Count; at++)
            if (!edges[at].Equals(cells[at].Edges)) drawing[cells[at]] = cells[at].Edged(edges[at]);

        var rule = DocxTableEdges.Rule(edges);
        var made = drawing.Count == 0 && rule == row.Rule && under == row.Under ? row : new DocxRow((DocxElement)Replaced(row, drawing), row.Look, row.Index, rule, under);
        memory?.Keep(typeof(RowEdged), row, new RowEdged(edges, made));
        return made;
    }

    /// <summary>A formatted row with its cells' edges settled, and the edges.</summary>
    private sealed record RowEdged(DocxCellEdges[] Edges, DocxRow Made);

    /// <summary>How a table is set, from what it says of itself and the document's styles: what every row and cell of it is formatted by.</summary>
    private sealed record TableSet(string? Style, DocxTableLook? Direct, DocxTableLook Look, DocxStyleCondition Whole, DocxTableConditions Conditions);

    private static TableSet SetOf(DocxElement table, Place place)
    {
        var styles = place.Facts.Styles;
        var direct = DocxTableLook.Of(table.Child(DocxSpaces.W, "tblPr"));
        var style = direct?.Style ?? styles.DefaultTableStyle;
        var whole = styles.TableCell(style, DocxTableConditions.Usual with { FirstRow = false, FirstColumn = false, RowBands = false }, 0, 0, 1, 1, 1, 1, 0);
        var look = direct?.Over(whole.Table) ?? whole.Table ?? new DocxTableLook();

        return new TableSet(style, direct, look, whole, look.Conditions ?? DocxTableConditions.Usual);
    }

    /// <summary>Whether <paramref name="row"/> says it heads every page its table runs onto.</summary>
    private static bool Heads(DocxElement row) => DocxValues.Switch(row.Child(DocxSpaces.W, "trPr")?.Child(DocxSpaces.W, "tblHeader")) == true;

    /// <summary>
    /// <paramref name="row"/>, holding <paramref name="cells"/>, formatted where it stands as <paramref name="stands"/> says in a table set as
    /// <paramref name="set"/> says: each cell set in its table's style's condition for where it stands, under its own, and what it holds formatted in it.
    /// </summary>
    private static DocxRow FormattedRow(DocxElement row, List<DocxElement> cells, RowStands stands, TableSet set, Place place)
    {
        var styles = place.Facts.Styles;
        var look = set.Look;

        // A row may set its cells otherwise than its table sets them (w:tblPrEx): its borders, its cells' margins and shade, which conditions it takes.
        var otherwise = DocxTableLook.Of(row.Child(DocxSpaces.W, "tblPrEx"));
        var direct = otherwise?.Over(set.Direct) ?? set.Direct;
        var conditions = otherwise?.Conditions ?? set.Conditions;
        DocxRowLook? rowLook = null;
        var rowCells = new Dictionary<DocxElement, ContentNode>(ReferenceEqualityComparer.Instance);

        for (var c = 0; c < cells.Count; c++)
        {
            var cell = cells[c];
            var condition = styles.TableCell(set.Style, conditions, stands.Row, c, stands.Rows, cells.Count, look.RowBand ?? 1, look.ColumnBand ?? 1, stands.HeaderRows);
            rowLook ??= condition.Row;

            var cellLook = DocxCellLook.Of(cell.Child(DocxSpaces.W, "tcPr"))?.Over(condition.Cell) ?? condition.Cell ?? new DocxCellLook();
            var cellTable = (direct?.Over(condition.Table?.Over(set.Whole.Table)) ?? condition.Table?.Over(set.Whole.Table) ?? look) with
            {
                Conditions = conditions,
            };

            // The column it starts at, how many it spans, and how many rows it reaches down: three to a cell, as the grid places them.
            var (column, span, down) = (stands.Grid[c * 3], stands.Grid[(c * 3) + 1], stands.Grid[(c * 3) + 2]);

            var inside = (DocxElement)Children(cell, place with { Table = condition, ParagraphStyle = null, InParagraph = false });
            rowCells[cell] = new DocxCell(inside, cellLook, cellTable, stands.Row, column, span, down);
        }

        var rowWalked = (DocxElement)Replaced(row, rowCells);
        return new DocxRow(rowWalked, DocxRowLook.Of(row.Child(DocxSpaces.W, "trPr"))?.Over(rowLook) ?? rowLook ?? new DocxRowLook(), stands.Row);
    }

    /// <summary>
    /// <paramref name="table"/>, which stands for <paramref name="was"/> changed only within its rows as <paramref name="within"/> says, followed from
    /// <paramref name="made"/>, what it was formatted as: each row written in formatted again where it stood — set as it was, its cells where they were
    /// in the grid, after the same counts and leaving them as it did — and every other row as it was formatted. Null where the change reaches what
    /// the table says of itself or a row's place in it, or a row leaves the counts otherwise than it did.
    /// </summary>
    private static ContentNode? FollowedTable(DocxElement table, ContentNode was, ContentNode made, IReadOnlyList<ChildChange> within, Place place)
    {
        if (place.Memory is not { } memory || made is not DocxTable formatted) return null;

        TableSet? set = null;
        var children = SyntaxChange.Followed(table.Children, was.Children, made.Children, within, (_, child, before, beforeMade, inside) =>
        {
            // What follows a row written in stands for what it was: its own characters, moved along, are what they were.
            if (inside is null) return child.Kind == DocxKinds.Element ? null : child;
            if (child is not DocxElement { Ignored: false, Space: DocxSpaces.W, Local: "tr" } row || before is not DocxElement stood) return null;

            if (memory.Recalled<RowAs>(typeof(RowAs), stood) is not { } kept || memory.Recalled<RowGrid>(typeof(RowGrid), stood) is not { } grid) return null;

            var cells = Cells(row).ToList();
            if (!GridOf(row, cells, memory).AsSpan().SequenceEqual(grid.Cells) || Heads(row) != Heads(stood)) return null;

            place.Counters.Restore(kept.Before);
            var again = FormattedRow(row, cells, kept.Stands, set ??= SetOf(table, place), place);
            if (!place.Counters.Stands(kept.After)) return null;

            // Its cells bordered as they were, every edge they share with the rows round it is settled as it was.
            if (beforeMade is not DocxRow drawn) return null;
            var (held, then) = (Cells(again).OfType<DocxCell>().ToList(), Cells(drawn).OfType<DocxCell>().ToList());
            if (held.Count != then.Count) return null;
            for (var at = 0; at < held.Count; at++)
                if (!Equals(held[at].Look.Borders, then[at].Look.Borders) || !Equals(held[at].Table, then[at].Table)) return null;

            memory.Keep(typeof(RowAs), row, new RowAs(kept.Stands, kept.Before, kept.After, again));
            return Edged(again, held, [.. then.Select(cell => cell.Edges)], drawn.Under, memory);
        });

        return children is { } followedParts ? formatted.With(followedParts) : null;
    }

    /// <summary>
    /// What <see cref="Walked"/> makes of <paramref name="node"/>, which stands for <paramref name="was"/> changed only among what it holds as
    /// <paramref name="within"/> says, followed from <paramref name="made"/> — through what holds blocks, and a table's rows — or null where what it
    /// comes to turns on what changed: a paragraph or a run, formatted again whole, or a change following cannot say what it reaches.
    /// </summary>
    private static ContentNode? Followed(ContentNode node, ContentNode was, ContentNode made, IReadOnlyList<ChildChange> within, Place place)
    {
        if (node is DocxElement { Ignored: false, Space: DocxSpaces.W } element)
            switch (element.Local)
            {
                case "p" or "r" or "sectPr": return null;
                case "tbl": return FollowedTable(element, was, made, within, place);
                case "txbxContent": place = place with { Table = null, ParagraphStyle = null, InParagraph = false }; break;
            }

        return FollowedChildren(node, was, made, within, place) is { } children ? SyntaxChange.Remade(node, children) : null;
    }

    /// <summary>
    /// What <see cref="Children"/> makes of <paramref name="node"/>'s children, followed: each block a change reached formatted again — followed down
    /// where it can be — after the counts it was formatted after, and leaving them as it did; every other as it was formatted. Null where a block
    /// written in leaves the counts otherwise, so blocks after it count again, or a run of blocks was made again.
    /// </summary>
    private static ContentList<ContentNode>? FollowedChildren(ContentNode node, ContentNode was, ContentNode made, IReadOnlyList<ChildChange> within, Place place)
    {
        if (place.Memory is not { } memory) return null;
        foreach (var change in within)
            if (change.Within is null) return null;

        return SyntaxChange.Followed(node.Children, was.Children, made.Children, within, (_, child, before, beforeMade, inside) =>
        {
            // What holds blocks is followed down to them, or not at all: walked whole here, it would count from wherever following left the counts.
            if (!child.IsOrigin) return inside is not null && before is not null && beforeMade is not null ? Followed(child, before, beforeMade, inside, place) : Walked(child, place);
            if (before is null || memory.Recalled<FormattedAs>(typeof(DocxFormatting), before) is not { } kept) return null;

            place.Counters.Restore(kept.Before);
            var again = inside is not null && beforeMade is not null ? Followed(child, before, beforeMade, inside, place) : null;
            if (again is null)
            {
                // Formatted again whole, from the counts it was formatted after — whatever following it as far as it went left them at.
                place.Counters.Restore(kept.Before);
                again = Walked(child, place);
            }

            if (!place.Counters.Stands(kept.After)) return null;

            memory.Keep(typeof(DocxFormatting), child, kept with { Made = again });
            return again;
        });
    }

    /// <summary>
    /// Where each of <paramref name="row"/>'s cells stands in its table's grid — the column it starts at, how many it spans, and how it merges with the
    /// rows below — as the row writes it: kept by the row as written, which is the same row until it is written in.
    /// </summary>
    private static (int Column, int Span, string? Merge)[] GridOf(DocxElement row, List<DocxElement> cells, StageMemory? memory)
    {
        if (memory?.Recalled<RowGrid>(typeof(RowGrid), row) is { } kept) return kept.Cells;

        var column = DocxRowLook.Of(row.Child(DocxSpaces.W, "trPr"))?.GridBefore ?? 0;
        var placed = new (int Column, int Span, string? Merge)[cells.Count];
        for (var at = 0; at < cells.Count; at++)
        {
            var cellLook = DocxCellLook.Of(cells[at].Child(DocxSpaces.W, "tcPr"));
            var span = Math.Max(1, cellLook?.Span ?? 1);
            placed[at] = (column, span, cellLook?.VerticalMerge);
            column += span;
        }

        memory?.Keep(typeof(RowGrid), row, new RowGrid(placed));
        return placed;
    }

    /// <summary>A row's cells as they stand in the grid, kept by the row as written.</summary>
    private sealed record RowGrid((int Column, int Span, string? Merge)[] Cells);

    /// <summary>Row <paramref name="r"/>'s cells in the grid as its formatting turns on them: each one's column, span, and the rows it reaches down.</summary>
    private static int[] Placing(List<(int Column, int Span, string? Merge)[]> columns, int r)
    {
        var cells = columns[r];
        var placing = new int[cells.Length * 3];
        for (var at = 0; at < cells.Length; at++)
        {
            var (column, span, merge) = cells[at];
            placing[at * 3] = column;
            placing[(at * 3) + 1] = span;
            placing[(at * 3) + 2] = merge == "restart" ? 1 + Below(columns, r, column) : merge == "continue" ? 0 : 1;
        }

        return placing;
    }

    /// <summary>
    /// Everything a row of a table comes to turns on, besides what it holds: the document's facts, how its table is set, where it stands among the
    /// rows, and where each of its cells stands in the grid — the column it starts at, how many it spans, and how many rows it reaches down, three to a cell.
    /// </summary>
    private sealed record RowStands(DocxFacts Facts, string? Style, DocxTableConditions Conditions, DocxTableLook? Direct, int Row, int Rows, int Cells,
                                    int HeaderRows, int RowBand, int ColumnBand, int[] Grid)
    {
        public bool Equals(RowStands? other) =>
            other is not null && ReferenceEquals(Facts, other.Facts) && Style == other.Style && Conditions.Equals(other.Conditions)
            && Equals(Direct, other.Direct) && Row == other.Row && Rows == other.Rows && Cells == other.Cells && HeaderRows == other.HeaderRows
            && RowBand == other.RowBand && ColumnBand == other.ColumnBand && Grid.AsSpan().SequenceEqual(other.Grid);

        public override int GetHashCode() => HashCode.Combine(Style, Row, Rows, Grid.Length);
    }

    /// <summary>A row as formatted, where it stood, and the counts of every list before it and after it.</summary>
    private sealed record RowAs(RowStands Stands, DocxCounts Before, DocxCounts After, ContentNode Made);

    /// <summary>How many rows below <paramref name="row"/> carry on a merge down in grid column <paramref name="column"/>.</summary>
    private static int Below(List<(int Column, int Span, string? Merge)[]> columns, int row, int column)
    {
        var count = 0;
        for (var r = row + 1; r < columns.Count; r++)
        {
        var carried = false;
        foreach (var cell in columns[r]) carried |= cell.Column == column && cell.Merge == "continue";
            if (!carried) break;
            count++;
        }

        return count;
    }

    private static IEnumerable<DocxElement> Rows(DocxElement table) => Through(table, "tr");

    private static IEnumerable<DocxElement> Cells(DocxElement row) => Through(row, "tc");

    /// <summary>The elements of <paramref name="local"/> under <paramref name="holder"/>, through content controls and custom markup holding them.</summary>
    private static IEnumerable<DocxElement> Through(DocxElement holder, string local)
    {
        foreach (var element in holder.Elements())
        {
            if (element.Space != DocxSpaces.W) continue;

            if (element.Local == local) yield return element;
            else if (element.Local is "sdt" && element.Child(DocxSpaces.W, "sdtContent") is { } content)
                foreach (var inner in Through(content, local)) yield return inner;
            else if (element.Local is "customXml" or "ins" or "del" or "moveTo" or "moveFrom")
                foreach (var inner in Through(element, local)) yield return inner;
        }
    }

    /// <summary><paramref name="node"/> with each element <paramref name="made"/> names, wherever under it, put in its place.</summary>
    private static ContentNode Replaced(ContentNode node, Dictionary<DocxElement, ContentNode> made)
    {
        if (node.IsLeaf) return node;

        var children = node.Children;
        ContentNode[]? rebuilt = null;

        for (var at = 0; at < children.Count; at++)
        {
            var child = children[at];
            var now = child is DocxElement element && made.TryGetValue(element, out var replaced) ? replaced
                    : child.Kind == DocxKinds.Element && child is DocxElement { Local: "sdt" or "sdtContent" or "customXml" or "ins" or "del" or "moveTo" or "moveFrom" } ? Replaced(child, made)
                    : child;
            if (ReferenceEquals(now, child)) continue;

            rebuilt ??= [.. children];
            rebuilt[at] = now;
        }

        return rebuilt is null ? node : node.With(rebuilt);
    }
}

/// <summary>
/// The counts of a story's lists as its paragraphs are passed, Word's way: each level counts on from its start, a level counting starts
/// every level below it again unless that level says otherwise, and lists that are instances of one definition count together — but a list
/// that sets a level's start counts on its own.
/// </summary>
internal sealed class DocxCounters(DocxNumbering numbering)
{
    private readonly Dictionary<(int Definition, int List), int?[]> _counts = [];

    public DocxListLabel? Counted(int list, DocxListLevel level, DocxRunLook mark)
    {
        if (numbering.DefinitionOf(list) is not { } definition) return null;

        var key = (definition, numbering.Restarts(list, level.Level) || Overridden(list) ? list : 0);
        if (!_counts.TryGetValue(key, out var counts)) _counts[key] = counts = new int?[9];

        counts[level.Level] = counts[level.Level] is { } was ? was + 1 : level.Start;

        for (var deeper = level.Level + 1; deeper < 9; deeper++)
        {
            var restart = numbering.Level(list, deeper)?.Restart;
            if (restart is null || (restart != 0 && level.Level < restart)) counts[deeper] = null;
        }

        var said = new int[level.Level + 1];
        for (var at = 0; at <= level.Level; at++) said[at] = counts[at] ?? numbering.Level(list, at)?.Start ?? 1;

        var text = level.Format == "bullet" ? level.Text : numbering.Label(list, level, said);
        var look = level.Run?.Over(mark) ?? mark;

        var picture = level.PictureBullet is { } id && numbering.PictureBullets.ContainsKey(id) ? id : null;
        return new DocxListLabel(text, look, level.Suffix, level.Justification, level.Level, list, picture);
    }

    private readonly Dictionary<int, bool> _overridden = [];

    private bool Overridden(int list)
    {
        if (_overridden.TryGetValue(list, out var known)) return known;

        var any = false;
        for (var level = 0; level < 9 && !any; level++) any = numbering.Restarts(list, level);

        return _overridden[list] = any;
    }

    /// <summary>Where every list's count stands now — compared by value, so a block counted from the same counts counts the same.</summary>
    public DocxCounts Snapshot() =>
        new([.. _counts.OrderBy(pair => pair.Key).Select(pair => (pair.Key, (int?[])pair.Value.Clone()))]);

    /// <summary>Every list's count set back to where <paramref name="counts"/> says it stood — counting into the counts already kept where they are.</summary>
    public void Restore(DocxCounts counts)
    {
        if (this.Stands(counts)) return;

        if (_counts.Count > counts.Lists.Count) _counts.Clear();

        foreach (var (key, values) in counts.Lists)
        {
            if (_counts.TryGetValue(key, out var mine)) values.AsSpan().CopyTo(mine);
            else _counts[key] = (int?[])values.Clone();
        }
    }

    /// <summary>Whether every list's count stands where <paramref name="counts"/> says — asked of where they stand, nothing copied.</summary>
    public bool Stands(DocxCounts counts)
    {
        if (_counts.Count != counts.Lists.Count) return false;

        foreach (var (key, values) in counts.Lists)
            if (!_counts.TryGetValue(key, out var mine) || !mine.AsSpan().SequenceEqual(values)) return false;

        return true;
    }
}

/// <summary>Where every list's count stood at one place in a story (<see cref="DocxCounters.Snapshot"/>), compared by value.</summary>
internal sealed record DocxCounts(IReadOnlyList<((int Definition, int List) Key, int?[] Counts)> Lists)
{
    public bool Equals(DocxCounts? other) =>
        other is not null && Lists.Count == other.Lists.Count
        && Lists.Zip(other.Lists).All(pair => pair.First.Key == pair.Second.Key && pair.First.Counts.AsSpan().SequenceEqual(pair.Second.Counts));

    public override int GetHashCode() => Lists.Count;
}
