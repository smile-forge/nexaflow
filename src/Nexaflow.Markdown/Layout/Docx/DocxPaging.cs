using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// A block of a section laid at its column's width: the paragraph or table it is, and its tree (<see cref="DocxBlockLaying"/>) — or, for a table,
/// its rows as laid (<see cref="Table"/>), which the paging puts down one by one and nothing draws as one tree.
///
/// <para>
/// <strong>A block kept is put down as it was laid.</strong> Its tree names the parts of the reading it was laid from (<see cref="LaidFrom"/>);
/// where the block stands in the reading now is made only when something asks (<see cref="Part"/>) — a page a reader reaches, put together — so
/// a keystroke makes nothing for the blocks of a long body it did not reach.
/// </para>
/// </summary>
internal sealed class DocxFlowBlock
{
    private readonly ContentPart? _holder;
    private readonly int _at;
    private ContentPart? _part;

    /// <summary>A block laid now from <paramref name="part"/>.</summary>
    public DocxFlowBlock(ContentPart part, LayoutTree? tree, double height)
    {
        _part = part;
        this.Node = part.Node;
        this.LaidFrom = part;
        this.Tree = tree;
        this.Height = height;
    }

    /// <summary>
    /// The block standing at <paramref name="at"/> in <paramref name="holder"/> as it now reads, laid as <paramref name="tree"/> from
    /// <paramref name="laidFrom"/> — the same block, as a reading before read it.
    /// </summary>
    public DocxFlowBlock(ContentPart holder, int at, ContentPart laidFrom, LayoutTree? tree, double height)
    {
        _holder = holder;
        _at = at;
        this.Node = holder.Node.Children[at];
        this.LaidFrom = laidFrom;
        this.Tree = tree;
        this.Height = height;
    }

    /// <summary>What the block is.</summary>
    public ContentNode Node { get; }

    /// <summary>The block as it now reads — made the first time it is asked for.</summary>
    public ContentPart Part => _part ??= _holder!.ChildAt(_at);

    /// <summary>The block as the reading its tree was laid from had it.</summary>
    public ContentPart LaidFrom { get; }

    /// <summary>Its tree as laid — none for a table, laid as its rows.</summary>
    public LayoutTree? Tree { get; }

    public double Height { get; }

    /// <summary>The table it is, laid as its rows — null for any other block.</summary>
    public DocxTableLaid? Table { get; init; }

    /// <summary><paramref name="mount"/>, one of the trees its tree puts down, put down for the block as it now reads.</summary>
    public LayoutMount Restated(LayoutMount mount) => ReferenceEquals(this.LaidFrom, this.Part) ? mount : new LayoutMount(mount, this.LaidFrom, this.Part);

    /// <summary>Its whole tree, mounted for the block as it now reads.</summary>
    public LayoutMount Mounted() => ReferenceEquals(this.LaidFrom, this.Part) ? new LayoutMount(this.Tree!) : new LayoutMount(this.Tree!, this.LaidFrom, this.Part);
}

/// <summary>
/// Something put down in a page's body, and where: a tree mounted as it is; a line of a block, a table's row, or a whole block, as laid — each mounted
/// for the reading the page is put together from only when it is asked for (<see cref="Mount"/>), so a page no reader reaches makes nothing for what
/// it holds.
/// </summary>
internal readonly record struct DocxPlaced
{
    private readonly LayoutMount? _mount;
    private readonly DocxRowLaid? _row;
    private readonly DocxFlowBlock? _block;

    /// <summary><paramref name="mount"/>, standing for what it names as it is, put down at <paramref name="at"/>.</summary>
    public DocxPlaced(LayoutMount mount, LayoutPoint at)
    {
        _mount = mount;
        this.At = at;
    }

    /// <summary><paramref name="line"/>, a tree <paramref name="block"/>'s tree puts down, put down at <paramref name="at"/>.</summary>
    public DocxPlaced(LayoutMount line, DocxFlowBlock block, LayoutPoint at)
    {
        _mount = line;
        _block = block;
        this.At = at;
    }

    /// <summary><paramref name="row"/> of <paramref name="table"/> put down at <paramref name="at"/>.</summary>
    public DocxPlaced(DocxRowLaid row, DocxFlowBlock table, LayoutPoint at)
    {
        _row = row;
        _block = table;
        this.At = at;
    }

    /// <summary><paramref name="block"/>'s whole tree put down at <paramref name="at"/>.</summary>
    public DocxPlaced(DocxFlowBlock block, LayoutPoint at)
    {
        _block = block;
        this.At = at;
    }

    /// <summary>Where it is put down on the page.</summary>
    public LayoutPoint At { get; init; }

    /// <summary>How tall it is.</summary>
    public double Height => _row?.Height ?? this.Tree.Piece(0).Box.Height;

    /// <summary>The tree put down, as it was laid — its parts those of the reading it was laid from.</summary>
    public LayoutTree Tree => _row?.Tree ?? _mount?.Tree ?? _block!.Tree!;

    /// <summary>The tree mounted for the reading the page is put together from, finding each part it names as that reading has it.</summary>
    public LayoutMount Mount() =>
        _row is not null ? _row.MountIn(_block!.Part)
        : _mount is null ? _block!.Mounted()
        : _block is null ? _mount
        : _block.Restated(_mount);
    }

/// <summary>A section of a document and the blocks it holds.</summary>
internal sealed record DocxFlowSection(DocxSection Section, IReadOnlyList<DocxFlowBlock> Blocks);

/// <summary>
/// One page as the paging fills it: its section, its number as it is counted and written, its paper in device-independent pixels, and what
/// stands on it — each tree put down where it stands, and what is drawn round them.
/// </summary>
internal sealed class DocxPage(DocxSection section, int sectionIndex, int number, bool firstOfSection)
{
    public DocxSection Section { get; } = section;

    public int SectionIndex { get; } = sectionIndex;

    /// <summary>Its number as counted — from where its section starts counting again.</summary>
    public int Number { get; } = number;

    public bool FirstOfSection { get; } = firstOfSection;

    public double Width => DocxUnits.Dip(Section.Width);

    public double Height => DocxUnits.Dip(Section.Height);

    /// <summary>What its body holds: each tree or table's row, and where it is put down on the page.</summary>
    public List<DocxPlaced> Body { get; } = [];

    /// <summary>The footnotes its body's text refers to, under their separator, each laid at its column's width, one under another from <see cref="Bottom"/>.</summary>
    public List<(LayoutTree Tree, double Height, double X)> Notes { get; } = [];

    /// <summary>The ids of the footnotes on it, so a note referred to twice on a page is set once.</summary>
    public HashSet<string> Noted { get; } = new(StringComparer.Ordinal);

    /// <summary>The drawings floating among its body's text, each where its anchor landed on it.</summary>
    public List<DocxAnchorAt> Anchors { get; } = [];

    /// <summary>The numbers its section gives its lines: each the number, and where its baseline ends, against the right of where it is set.</summary>
    public List<(string Number, LayoutPoint At)> Numbered { get; } = [];

    /// <summary>What is drawn on it round what its body holds — a paragraph's border, its shading — in the order drawn, behind the body.</summary>
    public List<Action<LayoutBuilder>> Behind { get; } = [];

    /// <summary>Where its body starts and ends down the page, once its header and footer are set.</summary>
    public double Top { get; set; }

    public double Bottom { get; set; }

    /// <summary>The trees its header and footer came to, where it has them, and where each is put down.</summary>
    public (LayoutTree Tree, LayoutPoint At)? Header { get; set; }

    public (LayoutTree Tree, LayoutPoint At)? Footer { get; set; }
}

/// <summary>
/// Pours a document's sections onto pages, as Word does: each block's lines or rows put down one under another in a column until it is full,
/// then the next column, then a new page — with each section starting where its kind says, a paragraph's space above and below it, a page
/// broken before a paragraph that asks, a paragraph kept with the next or kept whole, no line of a paragraph left alone at the top or bottom
/// of a page where it asks for that, a table's heading rows set again at the top of every page it runs onto, and the breaks written in the
/// text obeyed.
/// </summary>
internal sealed class DocxPaging(DocxTypesetting types, DocxBlockLaying blocks, string story, Func<DocxPage, bool, (LayoutTree Tree, double Height)?> margins, DocxNotesLaying notes)
{
    private readonly List<DocxPage> _pages = [];

    /// <summary>The page being filled, the column of it, and how far down that column is filled.</summary>
    private DocxPage? _page;
    private int _column;
    private double _y;
    private IReadOnlyList<(double Start, double Width)> _columns = [];

    /// <summary>Whether the column holds nothing yet because a page filled up — where a paragraph's space above it is dropped.</summary>
    private bool _natural;

    /// <summary>The paragraphs drawn round as one: their borders and shading, and the stretch of the column they cover.</summary>
    private Group? _group;

    private sealed class Group
    {
        public required DocxParagraphLook Look;
        public required double Top;
        public required double Bottom;
        public required double X;
        public required double Width;
        public bool OpensAbove = true;
    }

    /// <summary>Every section poured onto pages, in order.</summary>
    public IReadOnlyList<DocxPage> Pages(IReadOnlyList<DocxFlowSection> sections, IReadOnlyList<DocxFlowBlock> endnotes)
    {
        var number = 1;
        for (var s = 0; s < sections.Count; s++)
        {
            var section = sections[s].Section;
            if (section.PageNumberStart is { } start) number = start;

            // A section numbering its lines starts its count again unless it carries on the count of one before it.
            if (section.LineNumbers is { } numbering && (numbering.Restart != "continuous" || !_numbered)) _lineNumber = numbering.Start;
            if (section.LineNumbers is not null) _numbered = true;
            else if (_page is not null) number = _page.Number + 1;

            switch (s == 0 ? "nextPage" : section.Begins)
            {
                case "continuous" when _page is not null:
                    Continue(section);
                    break;

                case "nextColumn" when _page is not null && _column + 1 < _columns.Count:
                    Close();
                    _column++;
                    _y = _page.Top;
                    break;

                case "evenPage" or "oddPage" when _page is not null:
                    var parity = section.Begins == "evenPage" ? 0 : 1;
                    var next = section.PageNumberStart ?? _page.Number + 1;
                    if (next % 2 != parity)
                    {
                        NewPage(section, s, next, first: true);
                        next++;
                    }

                    NewPage(section, s, next, first: true);
                    break;

                default:
                    NewPage(section, s, s == 0 ? number : section.PageNumberStart ?? _page!.Number + 1, first: true);
                    break;
            }

            Flow(sections[s], s);
        }

        // The endnotes follow the document's text, on from where it ends.
        if (endnotes.Count > 0 && sections.Count > 0) Flow(new DocxFlowSection(sections[^1].Section, endnotes), sections.Count - 1);

        Close();
        if (_page is null) NewPage(sections.Count > 0 ? sections[0].Section : DocxSection.Usual, 0, 1, first: true);

        foreach (var page in _pages) Aligned(page);
        return _pages;
    }

    // ── Pages and columns ───────────────────────────────────────────────────

    private void NewPage(DocxSection section, int sectionIndex, int number, bool first)
    {
        Close();

        var page = new DocxPage(section, sectionIndex, number, first);
        if (section.LineNumbers is { Restart: "newPage" } numbering) _lineNumber = numbering.Start;
        var top = DocxUnits.Dip(section.Top);
        var bottom = page.Height - DocxUnits.Dip(section.Bottom);

        // A header or footer taller than its margin pushes the body back from it, unless the margin is written to be kept exactly.
        if (margins(page, true) is { } header)
        {
            var at = DocxUnits.Dip(section.Header);
            page.Header = (header.Tree, new LayoutPoint(Left(section), at));
            if (!section.TopExact) top = Math.Max(top, at + header.Height);
        }

        if (margins(page, false) is { } footer)
        {
            var at = page.Height - DocxUnits.Dip(section.Footer) - footer.Height;
            page.Footer = (footer.Tree, new LayoutPoint(Left(section), at));
            if (!section.BottomExact) bottom = Math.Min(bottom, at);
        }

        page.Top = top;
        page.Bottom = Math.Max(bottom, top + 24);

        _pages.Add(page);
        _page = page;
        _columns = Columned(section);
        _column = 0;
        _y = top;
        _natural = false;
    }

    /// <summary>A section starting on the page the last one ends on: its columns from where the last left off.</summary>
    private void Continue(DocxSection section)
    {
        Close();

        var tallest = _y;
        _columns = Columned(section);
        _column = 0;
        _y = tallest;
    }

    private IReadOnlyList<(double Start, double Width)> Columned(DocxSection section) =>
        [.. section.ColumnPlaces().Select(column => (DocxUnits.Dip(column.Start), DocxUnits.Dip(column.Width)))];

    /// <summary>Where a section's text starts across its pages: its left margin, and its gutter.</summary>
    private static double Left(DocxSection section) => DocxUnits.Dip(section.Start + section.Gutter);

    private double ColumnX => Left(_page!.Section) + _columns[_column].Start;

    private double ColumnWidth => _columns[_column].Width;

    /// <summary>The next column of the page, or a new page where it has no more.</summary>
    private void Next()
    {
        Close();
        if (_column + 1 < _columns.Count)
        {
            _column++;
            _y = _page!.Top;
        }
        else NewPage(_page!.Section, _page.SectionIndex, _page.Number + 1, first: false);

        _natural = true;
    }

    private bool AtTop => _y <= _page!.Top + 0.01;

    private double Room => _page!.Bottom - _y;

    // ── Flowing ─────────────────────────────────────────────────────────────

    private void Flow(DocxFlowSection section, int index)
    {
        DocxParagraph? above = null;
        for (var at = 0; at < section.Blocks.Count; at++)
        {
            var block = section.Blocks[at];
            var below = at + 1 < section.Blocks.Count ? section.Blocks[at + 1] : null;

            switch (block.Node)
            {
                case DocxParagraph paragraph:
                    Paragraph(block, paragraph, above, below);
                    above = paragraph;
                    break;

                case DocxTable table:
                    Table(block, table);
                    above = null;
                    break;

                default:
                    Whole(block);
                    above = null;
                    break;
            }
        }
    }

    /// <summary>The space a paragraph leaves above it, in device-independent pixels — none against one of its own style where it says so.</summary>
    public static double Before(DocxParagraph paragraph, DocxParagraph? above, bool first)
    {
        var look = paragraph.Look;
        if (look.ContextualSpacing == true && above is not null && above.Look.Style == look.Style) return 0;
        if (look.BeforeAuto == true) return first ? 0 : DocxUnits.Dip(14);

        return DocxUnits.Dip(look.Before ?? 0);
    }

    /// <summary>The space a paragraph leaves below it — none against one of its own style where it says so.</summary>
    public static double After(DocxParagraph paragraph, DocxParagraph? below)
    {
        var look = paragraph.Look;
        if (look.ContextualSpacing == true && below is not null && below.Look.Style == look.Style) return 0;
        if (look.AfterAuto == true) return DocxUnits.Dip(14);

        return DocxUnits.Dip(look.After ?? 0);
    }

    private void Paragraph(DocxFlowBlock block, DocxParagraph paragraph, DocxParagraph? above, DocxFlowBlock? below)
    {
        var look = paragraph.Look;
        var lines = DocxBlockLaying.Lines(block.Tree!);
        var before = Before(paragraph, above, first: false);
        var after = After(paragraph, below?.Node as DocxParagraph);

        if (look.PageBreakBefore == true && !AtTop) Next();
        if (_natural && AtTop) before = 0;

        var whole = lines.Sum(line => line.Height);

        // Kept whole, or kept with what follows: moved to the next page where it would not fit here and would there.
        var needed = before + (look.KeepLines == true ? whole : lines.Count > 0 ? lines[0].Height : 0);
        if (look.KeepNext == true && below is not null) needed = before + whole + after + FirstOf(below);
        if (!AtTop && needed > Room && needed <= _page!.Bottom - _page.Top)
        {
            Next();
            before = 0;
        }

        // A paragraph's first line is not left alone at the bottom of a page.
        if (look.WidowControl == true && lines.Count > 1 && !AtTop && before + lines[0].Height <= Room && before + lines[0].Height + lines[1].Height > Room)
        {
            Next();
            before = 0;
        }

        _y += before;
        var mark = (Lines: lines, Index: 0);
        var top = _y;

        for (var at = 0; at < lines.Count; at++)
        {
            var (line, _, height, breaks) = lines[at];

            if (height + Noting(line.Tree) > Room && !AtTop)
            {
                // Nor its last line alone at the top of the next: the line before it goes too.
                var left = lines.Count - at;
                if (look.WidowControl == true && left == 1 && at >= 2 && at > mark.Index + 1)
                {
                    Unplace(1);
                    at--;
                    height = lines[at].Height;
                }

                Decorate(paragraph, mark.Index, at, lines, closesBelow: false);
                Next();
                mark.Index = at;
                (line, _, height, breaks) = lines[at];
                top = _y;
            }

            var placed = new DocxPlaced(line, block, new LayoutPoint(ColumnX, _y));
            _page!.Body.Add(placed);
            Numbered(look, line.Tree);
            Anchors(placed, top);
            Noted(line.Tree);
            _y += height;
            _natural = false;

            if (breaks is not null)
            {
                Decorate(paragraph, mark.Index, at + 1, lines, closesBelow: false);
                if (breaks == "column") Next();
                else
                {
                    Close();
                    NewPage(_page.Section, _page.SectionIndex, _page.Number + 1, first: false);
                }

                _natural = false;
                mark.Index = at + 1;
            }
        }

        Decorate(paragraph, mark.Index, lines.Count, lines, closesBelow: true);
        _y += after;
    }

    /// <summary>The lines counted so far where the section numbers them, and whether any section before has.</summary>
    private int _lineNumber;
    private bool _numbered;

    /// <summary>
    /// Counts a line of the body just placed, where its section numbers lines and its paragraph is not left out, and numbers it where the count
    /// is one the section shows: to the left of the column, the section's distance off, on the line's baseline. Tables, headers, footers, notes
    /// and text boxes are not counted, as Word counts them.
    /// </summary>
    private void Numbered(DocxParagraphLook look, LayoutTree line)
    {
        if (_page!.Section.LineNumbers is not { } numbering || look.SuppressLineNumbers == true) return;

        _lineNumber++;
        if (_lineNumber % numbering.Every != 0) return;

        _page.Numbered.Add((_lineNumber.ToString(System.Globalization.CultureInfo.InvariantCulture),
                            new LayoutPoint(ColumnX - DocxUnits.Dip(numbering.Distance), _y + DocxBlockLaying.Baseline(line))));
    }

    /// <summary>The drawings anchored in <paramref name="placed"/>, each where its anchor lands on the page — found through its mount, only where it anchors any.</summary>
    private void Anchors(DocxPlaced placed, double paragraphTop)
    {
        if (!DocxFloating.HoldsAnchors(placed.Tree)) return;

        _anchored.Clear();
        DocxFloating.Anchored(placed.Mount(), new LayoutPoint(ColumnX, _y), _anchored);

        foreach (var (part, drawing, line, x) in _anchored)
            _page!.Anchors.Add(new DocxAnchorAt(part, drawing, line.Y, paragraphTop, x, ColumnX, ColumnWidth, story));
    }

    /// <summary>The drawings anchored in the line being put down, gathered into one list for every line.</summary>
    private readonly List<(ContentPart Part, Nexaflow.Markdown.Docx.Drawing.DocxDrawing Drawing, LayoutPoint Line, double X)> _anchored = [];

    /// <summary>
    /// How much room the footnotes <paramref name="tree"/> refers to take that the page does not hold yet — the separator above them with the
    /// first — so a line goes to the next page with its notes where they do not fit beside it.
    /// </summary>
    private double Noting(LayoutTree tree)
    {
        var room = 0.0;
        var first = _page!.Notes.Count == 0;
        foreach (var id in Footnotes(tree))
        {
            if (_page.Noted.Contains(id) || notes.Footnote(id, ColumnWidth) is not { } laid) continue;

            if (first && notes.Separator(ColumnWidth) is { } separator) room += separator.Height;
            first = false;
            room += laid.Height;
        }

        return room;
    }

    /// <summary>Sets the footnotes <paramref name="tree"/> refers to at the foot of the page, the room they take taken from its body.</summary>
    private void Noted(LayoutTree tree)
    {
        foreach (var id in Footnotes(tree))
        {
            if (!_page!.Noted.Add(id) || notes.Footnote(id, ColumnWidth) is not { } laid) continue;

            if (_page.Notes.Count == 0 && notes.Separator(ColumnWidth) is { } separator)
            {
                _page.Notes.Add((separator.Tree, separator.Height, ColumnX));
                _page.Bottom -= separator.Height;
            }

            _page.Notes.Add((laid.Tree, laid.Height, ColumnX));
            _page.Bottom -= laid.Height;
        }
    }

    /// <summary>
    /// The ids of the footnotes <paramref name="tree"/> refers to, through every tree it puts down, in order — found once for a tree, which never changes,
    /// and kept with it for as long as it lives, so a row or a line kept from one laying to the next is not walked again for them.
    /// </summary>
    private static string[] Footnotes(LayoutTree tree) => FootnotesHeld.GetValue(tree, static held =>
    {
        var into = new List<string>();
        Footnoted(held, into);
        return into.Count == 0 ? [] : [.. into];

        static void Footnoted(LayoutTree tree, List<string> into)
        {
            for (var piece = 0; piece < tree.Count; piece++)
            {
                if (tree.MountOf(piece) is { } mount)
                {
                    Footnoted(mount.Tree, into);
                    continue;
                }

                if (tree.PartOf(piece)?.TreePart()?.Node is DocxNoteMark { Endnote: false, InNote: false } mark) into.Add(mark.Id);
            }
        }
    });

    /// <summary>The footnotes each tree refers to, kept by the tree.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<LayoutTree, string[]> FootnotesHeld = new();

    /// <summary>Takes back the last <paramref name="count"/> lines put down on the page.</summary>
    private void Unplace(int count)
    {
        for (var taken = 0; taken < count && _page!.Body.Count > 0; taken++)
        {
            var placed = _page.Body[^1];
            _page.Body.RemoveAt(_page.Body.Count - 1);
            _y -= placed.Height;
        }
    }

    /// <summary>How tall the first thing of <paramref name="block"/> is — its first line, or its first row — with the space above it.</summary>
    private static double FirstOf(DocxFlowBlock block)
    {
        if (block.Node is DocxParagraph paragraph)
        {
            var lines = DocxBlockLaying.Lines(block.Tree!);
            return Before(paragraph, null, first: false) + (lines.Count > 0 ? lines[0].Height : 0);
        }

        if (block.Table is { } table) return table.Rows.Count > 0 ? table.Rows[0].Height : 0;

        return block.Height;
    }

    private void Table(DocxFlowBlock block, DocxTable table)
    {
        Close();

        var rows = block.Table!.Rows;
        for (var at = 0; at < rows.Count; at++)
        {
            var row = rows[at];
            if (row.Height + Noting(row.Tree) > Room && !AtTop)
            {
                Next();

                // The rows heading the table head every page it runs onto — copies, standing for nothing written, so the caret stays in the first.
                if (at >= table.HeaderRows)
                    for (var header = 0; header < table.HeaderRows && header < rows.Count; header++)
                    {
                        _page!.Body.Add(new DocxPlaced(new LayoutMount(Heading(rows[header].Tree)), new LayoutPoint(ColumnX, _y)));
                        _y += rows[header].Height;
                    }
            }

            var placed = new DocxPlaced(row, block, new LayoutPoint(ColumnX, _y));
            _page!.Body.Add(placed);
            Anchors(placed, _y);
            Noted(row.Tree);
            _y += row.Height;
            _natural = false;
        }
    }

    /// <summary><paramref name="tree"/> standing for nothing written, and every tree it puts down too — a copy a reader can see and never write in.</summary>
    private static LayoutTree Unparted(LayoutTree tree)
    {
        Dictionary<int, LayoutMount>? mounts = null;
        foreach (var (at, mount) in tree.Mounts) (mounts ??= [])[at] = new LayoutMount(Unparted(mount.Tree));

        return tree.Parted(new ISourcePart?[tree.Count], mounts);
    }

    /// <summary>
    /// A heading row's copy, standing for nothing written (<see cref="Unparted"/>) — made once for the row's tree, which never changes, and kept with it,
    /// so every page a long table runs onto, laid again for every key, puts down the one copy.
    /// </summary>
    private static LayoutTree Heading(LayoutTree row) => Headings.GetValue(row, Unparted);

    /// <summary>Each heading row's copy, kept by the row's tree.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<LayoutTree, LayoutTree> Headings = new();

    /// <summary>A block put down whole where it falls — what holds several blocks of its own.</summary>
    private void Whole(DocxFlowBlock block)
    {
        Close();
        if (block.Height > Room && !AtTop) Next();

        _page!.Body.Add(new DocxPlaced(block, new LayoutPoint(ColumnX, _y)));
        _y += block.Height;
        _natural = false;
    }

    // ── Borders and shading ─────────────────────────────────────────────────

    /// <summary>
    /// What a paragraph's lines <paramref name="from"/> up to <paramref name="to"/> put down on this page cover, drawn round as its borders and
    /// shading say — joined with the paragraph above where both are drawn alike, as Word draws a run of them.
    /// </summary>
    private void Decorate(DocxParagraph paragraph, int from, int to, List<(LayoutMount Line, double Top, double Height, string? Breaks)> lines, bool closesBelow)
    {
        var look = paragraph.Look;
        var bordered = Drawn(look.BorderTop) || Drawn(look.BorderBottom) || Drawn(look.BorderStart) || Drawn(look.BorderEnd) || Drawn(look.BorderBetween);
        var shaded = DocxColours.Shaded(look.Shade, types.Facts.Theme, 0xFF000000) is not null;

        if (!bordered && !shaded)
        {
            Close();
            return;
        }

        var height = 0.0;
        for (var at = from; at < to; at++) height += lines[at].Height;

        var bottom = _y;
        var top = bottom - height;
        var x = ColumnX + DocxUnits.Dip(look.Start ?? 0);
        var width = ColumnWidth - DocxUnits.Dip(look.Start ?? 0) - DocxUnits.Dip(look.End ?? 0);

        if (_group is { } group && Alike(group.Look, look) && Math.Abs(group.X - x) < 0.5 && Math.Abs(group.Width - width) < 0.5 && top - group.Bottom < DocxUnits.Dip(48))
        {
            // Between two paragraphs drawn alike: one stretch, with the border between them where they have one.
            if (Drawn(look.BorderBetween))
            {
                var between = top - ((top - group.Bottom) / 2);
                var border = look.BorderBetween!;
                var line = (x, between, width);
                _page!.Behind.Add(build => blocks.Border(build, border, new LayoutPoint(line.x, line.between), new LayoutPoint(line.x + line.width, line.between)));
            }

            group.Bottom = bottom;
        }
        else
        {
            Close();
            _group = new Group { Look = look, Top = top, Bottom = bottom, X = x, Width = width };
        }

        if (!closesBelow) Close();
    }

    private static bool Drawn(DocxBorder? border) => border is { IsNone: false };

    private static bool Alike(DocxParagraphLook one, DocxParagraphLook other) =>
        Equals(one.BorderTop, other.BorderTop) && Equals(one.BorderBottom, other.BorderBottom) && Equals(one.BorderStart, other.BorderStart)
        && Equals(one.BorderEnd, other.BorderEnd) && Equals(one.BorderBetween, other.BorderBetween) && Equals(one.Shade, other.Shade);

    /// <summary>Draws the paragraphs gathered as one, and lets them go.</summary>
    private void Close()
    {
        if (_group is not { } group || _page is null)
        {
            _group = null;
            return;
        }

        _group = null;
        var look = group.Look;
        var space = (Top: Space(look.BorderTop), Bottom: Space(look.BorderBottom), Start: Space(look.BorderStart), End: Space(look.BorderEnd));
        var box = new LayoutRect(group.X - space.Start, group.Top - space.Top, group.Width + space.Start + space.End, group.Bottom - group.Top + space.Top + space.Bottom);

        if (DocxColours.Shaded(look.Shade, types.Facts.Theme, 0xFF000000) is { } fill)
        {
            var ink = types.Ink(fill);
            _page.Behind.Add(build => build.Draw(new WashMark(box, ink)));
        }

        _page.Behind.Add(build =>
        {
            blocks.Border(build, look.BorderTop, new LayoutPoint(box.X, box.Y), new LayoutPoint(box.Right, box.Y));
            blocks.Border(build, look.BorderBottom, new LayoutPoint(box.X, box.Bottom), new LayoutPoint(box.Right, box.Bottom));
            blocks.Border(build, look.BorderStart, new LayoutPoint(box.X, box.Y), new LayoutPoint(box.X, box.Bottom));
            blocks.Border(build, look.BorderEnd, new LayoutPoint(box.Right, box.Y), new LayoutPoint(box.Right, box.Bottom));
        });
    }

    private static double Space(DocxBorder? border) => border is { IsNone: false } ? DocxUnits.Dip(border.Space + border.Width) : 0;

    /// <summary>A page's body stood where its section says up and down the page: at the top, in the middle, at the bottom.</summary>
    private static void Aligned(DocxPage page)
    {
        if (page.Section.VerticalAlign is not ("center" or "bottom") || page.Body.Count == 0) return;

        var reached = page.Body.Max(placed => placed.At.Y + placed.Height);
        var free = page.Bottom - reached;
        if (free <= 0) return;

        var by = page.Section.VerticalAlign == "center" ? free / 2 : free;
        for (var at = 0; at < page.Body.Count; at++)
            page.Body[at] = page.Body[at] with { At = new LayoutPoint(page.Body[at].At.X, page.Body[at].At.Y + by) };
    }
}
