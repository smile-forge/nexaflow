using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// Where a block stands in the reading being laid: the part holding it and its place among that part's children, its own part made only when asked.
/// Kept by the block from one laying to the next and told each time where it now stands, so what a page kept from a laying before put down for the
/// block is found in the reading as it now is.
/// </summary>
internal sealed class DocxBlockAt
{
    private ContentPart? _holder;
    private int _at;
    private ContentPart? _part;

    /// <summary>Says the block stands at <paramref name="at"/> in <paramref name="holder"/>.</summary>
    public DocxBlockAt Stands(ContentPart holder, int at)
    {
        if (!ReferenceEquals(_holder, holder) || _at != at) (_holder, _at, _part) = (holder, at, null);
        return this;
    }

    /// <summary>Says the block is <paramref name="part"/>.</summary>
    public DocxBlockAt Is(ContentPart part)
    {
        (_holder, _at, _part) = (part.Parent, part.Order, part);
        return this;
    }

    /// <summary>The block as the reading it was last said to stand in reads it.</summary>
    public ContentPart Part => _part ??= _holder!.ChildAt(_at);

    /// <summary>Where the block begins in that reading — found without making its part.</summary>
    public int Start => _part?.Start ?? _holder!.ChildSpan(_at).Start;
}

/// <summary>
/// What a page starts with: the section the pouring was in — the endnotes one past the last — the block of it, and the line or row of that block; what
/// the pouring carried onto the page — whether a page filling up began it, and the count of lines numbered — and whether anything was put down on it
/// at all, a page left empty by a section starting on an odd or even page starting with nothing.
/// </summary>
internal readonly record struct DocxPageStart(int Section, int Block, int Item, bool Natural, int LineNumber, bool Numbered, bool Placed)
{
    /// <summary>Where it stands in what is poured, against <paramref name="at"/>: before it, the same, after it.</summary>
    public int Against((int Section, int Block, int Item) at) =>
        this.Section != at.Section ? this.Section.CompareTo(at.Section) : this.Block != at.Block ? this.Block.CompareTo(at.Block) : this.Item.CompareTo(at.Item);
}

/// <summary>
/// One pouring of a document onto pages: its pages, what each starts with, and what was poured — the sections' blocks, and the endnotes' — kept from one
/// laying to the next, so the next pours again only from the page a change reaches and takes the pages after it as they were once a page starts as one of
/// them did (<see cref="DocxPaging.Pages"/>). <see cref="Read"/> is the reading it was poured for.
/// </summary>
internal sealed class DocxPoured(IReadOnlyList<DocxPage> pages, IReadOnlyList<DocxPageStart> starts, IReadOnlyList<DocxFlowSection> sections, IReadOnlyList<DocxFlowBlock> endnotes)
{
    public IReadOnlyList<DocxPage> Pages { get; } = pages;

    public IReadOnlyList<DocxPageStart> Starts { get; } = starts;

    public IReadOnlyList<DocxFlowSection> Sections { get; } = sections;

    public IReadOnlyList<DocxFlowBlock> Endnotes { get; } = endnotes;

    public ContentNode? Read { get; init; }
}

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
    private readonly DocxBlockAt _where;

    /// <summary>A block laid now from <paramref name="part"/>.</summary>
    public DocxFlowBlock(ContentPart part, LayoutTree? tree, double height) : this(new DocxBlockAt().Is(part), part.Node, part, tree, height)
    {
    }

    /// <summary>
    /// The block <paramref name="node"/>, standing where <paramref name="where"/> says in the reading being laid, laid as <paramref name="tree"/> from
    /// <paramref name="laidFrom"/> — the very block, or the same as a reading before read it.
    /// </summary>
    public DocxFlowBlock(DocxBlockAt where, ContentNode node, ContentPart laidFrom, LayoutTree? tree, double height)
    {
        _where = where;
        this.Node = node;
        this.LaidFrom = laidFrom;
        this.Tree = tree;
        this.Height = height;
    }

    /// <summary>What the block is.</summary>
    public ContentNode Node { get; }

    /// <summary>The block as the reading being laid reads it — made the first time it is asked for.</summary>
    public ContentPart Part => _where.Part;

    /// <summary>Where the block begins in the reading being laid — found without making its part.</summary>
    public int Start => _where.Start;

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

    /// <summary>The table's row it puts down, where it puts one down.</summary>
    internal DocxRowLaid? Row => _row;

    /// <summary>The block it puts down, or a line or a row of — null for a tree standing for what it names as it is.</summary>
    internal DocxFlowBlock? Block => _block;

    /// <summary>The mount it was put down with as laid — a line of a block's tree, or a tree standing for what it names as it is — or null.</summary>
    internal LayoutMount? Laid => _mount;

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

    /// <summary>
    /// The footnotes its body's text refers to, under their separator — the note's id, none for the separator — each laid at its column's width,
    /// one under another from <see cref="Bottom"/>.
    /// </summary>
    public List<(string? Id, LayoutTree Tree, double Height, double X, double Width)> Notes { get; } = [];

    /// <summary>What poured it — a page kept from a pouring before is put down from the reading it was poured for, and its notes found again.</summary>
    public object? Poured { get; set; }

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
internal sealed class DocxPaging(DocxTypesetting types, DocxBlockLaying blocks, string story, Func<DocxPage, bool, (LayoutTree Tree, double Height)?> margins, DocxNotesLaying notes,
                                 DocxPoured? kept = null)
{
    private readonly List<DocxPage> _pages = [];

    /// <summary>What each page starts with, one for each page.</summary>
    private readonly List<DocxPageStart> _starts = [];

    /// <summary>What is about to be poured: the section — the endnotes one past the last — the block of it, and the line or row of that block.</summary>
    private (int Section, int Block, int Item) _at;

    /// <summary>Whether the page being filled holds nothing yet, so what is put down next is what it starts with.</summary>
    private bool _fresh;

    /// <summary>The last of what is poured that the kept pouring poured otherwise: a page starting after it can be the kept page that started there.</summary>
    private (int Section, int Block, int Item) _otherwiseTo = (int.MaxValue, 0, 0);

    /// <summary>Where the pouring took the kept pouring's pages from — the first of them among its pages — or null where it took none after what it poured.</summary>
    private int? _joined;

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

    /// <summary>
    /// Every section poured onto pages, in order, then the endnotes — poured again only from the page a change reaches where the pouring before is kept
    /// (<see cref="Resumed"/>): its pages before that taken as they were, and its pages after the change taken as they were from the first page that starts
    /// as one of them did, at the same place among the pages, after everything poured otherwise.
    /// </summary>
    public DocxPoured Pages(IReadOnlyList<DocxFlowSection> sections, IReadOnlyList<DocxFlowBlock> endnotes)
    {
        var resumed = kept is not null ? this.Resumed(kept, sections, endnotes) : null;
        var (fromSection, fromBlock, fromItem) = (0, 0, 0);
        var pouredFrom = 0;

        if (resumed is { } resume)
        {
            // Nothing is poured otherwise: every page is the page it was.
            if (resume.Page >= kept!.Pages.Count) return new DocxPoured(kept.Pages, kept.Starts, sections, endnotes);

            for (var at = 0; at < resume.Page; at++)
            {
                _pages.Add(kept.Pages[at]);
                _starts.Add(kept.Starts[at]);
            }

            // The page poured again begun as it was, carrying what the pouring carried onto it.
            var was = kept.Pages[resume.Page];
            var start = kept.Starts[resume.Page];
            NewPage(was.Section, was.SectionIndex, was.Number, was.FirstOfSection);
            (_natural, _lineNumber, _numbered) = (start.Natural, start.LineNumber, start.Numbered);
            (fromSection, fromBlock, fromItem) = (start.Section, start.Block, start.Item);
            _otherwiseTo = resume.OtherwiseTo;
            pouredFrom = resume.Page;
        }

        var number = 1;
        for (var s = fromSection; s < sections.Count && _joined is null; s++)
        {
            var section = sections[s].Section;
            var resuming = resumed is not null && s == fromSection;
            _at = (s, resuming ? fromBlock : 0, resuming ? fromItem : 0);

            // The section the pouring resumes in was begun on a page before.
            if (!resuming) number = this.Begun(section, s, number);

            Flow(sections[s], s, resuming ? fromBlock : 0, resuming ? fromItem : 0);
        }

        // The endnotes follow the document's text, on from where it ends.
        if (_joined is null && endnotes.Count > 0 && sections.Count > 0)
        {
            var resuming = resumed is not null && fromSection == sections.Count;
            Flow(new DocxFlowSection(sections[^1].Section, endnotes), sections.Count, resuming ? fromBlock : 0, resuming ? fromItem : 0);
        }

        if (_joined is null)
        {
            Close();
            if (_page is null) NewPage(sections.Count > 0 ? sections[0].Section : DocxSection.Usual, 0, 1, first: true);
            if (_fresh) _starts[^1] = this.Start(placed: false) with { Section = sections.Count + 1, Block = 0, Item = 0 };
        }

        for (var at = pouredFrom; at < (_joined ?? _pages.Count); at++) Aligned(_pages[at]);
        return new DocxPoured(_pages, _starts, sections, endnotes);
    }

    /// <summary>Begins section <paramref name="s"/>, where its kind says — on from the page before, on a new page, an odd or an even one — and hands back the count of pages.</summary>
    private int Begun(DocxSection section, int s, int number)
    {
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

        return number;
    }

    /// <summary>What the page being filled starts with: what is about to be poured, and what the pouring carries onto it.</summary>
    private DocxPageStart Start(bool placed) => new(_at.Section, _at.Block, _at.Item, _natural, _lineNumber, _numbered, placed);

    /// <summary>
    /// Says something is about to be put down, standing for what is about to be poured (<see cref="_at"/>): a page holding nothing yet starts with it. Where
    /// the kept pouring's page at the same place among the pages started there too, set out as this one is, after everything poured otherwise, the kept pages
    /// are taken from there on — and true is handed back, so the pouring stops.
    /// </summary>
    private bool Placing()
    {
        if (!_fresh) return false;

        _fresh = false;
        var start = this.Start(placed: true);
        _starts[^1] = start;

        var index = _pages.Count - 1;
        if (kept is null || start.Against(_otherwiseTo) <= 0 || index >= kept.Pages.Count || kept.Starts[index] != start) return false;

        var page = _page!;
        var was = kept.Pages[index];
        // Set out as the kept page was: the same section, number and place — what its margins and so where its body starts and ends follow from, the
        // kept page's foot raised since by the notes it holds.
        if (!ReferenceEquals(was.Section, page.Section) || was.SectionIndex != page.SectionIndex || was.Number != page.Number || was.FirstOfSection != page.FirstOfSection
            || was.Top != page.Top)
            return false;

        _pages.RemoveAt(index);
        _starts.RemoveAt(index);
        for (var at = index; at < kept.Pages.Count; at++)
        {
            _pages.Add(kept.Pages[at]);
            _starts.Add(kept.Starts[at]);
        }

        _joined = index;
        return true;
    }

    /// <summary>
    /// Where pouring begins again from the kept pouring (<paramref name="kept"/>): the page holding what stands just before the first thing poured otherwise —
    /// where what follows it was decided — moved back to where the paragraph it starts inside starts, and to where a paragraph kept with the next is; with the
    /// last thing poured otherwise. Every kept page where nothing is poured otherwise; null where everything is poured again: the sections or their blocks are
    /// more or fewer than kept, set otherwise, or the first page is the one to pour again from.
    /// </summary>
    private (int Page, (int Section, int Block, int Item) OtherwiseTo)? Resumed(DocxPoured kept, IReadOnlyList<DocxFlowSection> sections, IReadOnlyList<DocxFlowBlock> endnotes)
    {
        if (kept.Sections.Count != sections.Count || kept.Endnotes.Count != endnotes.Count || kept.Pages.Count == 0) return null;

        (int Section, int Block, int Item)? first = null;
        var last = (0, 0, 0);
        for (var s = 0; s <= sections.Count; s++)
        {
            var (was, now) = s < sections.Count ? (kept.Sections[s].Blocks, sections[s].Blocks) : (kept.Endnotes, endnotes);
            if (was.Count != now.Count || (s < sections.Count && !Equals(kept.Sections[s].Section, sections[s].Section))) return null;

            for (var b = 0; b < now.Count; b++)
            {
                if (Otherwise(was[b], now[b]) is not { } items) continue;

                first ??= (s, b, items.First);
                last = (s, b, items.Last);
            }
        }

        if (first is not { } from) return (kept.Pages.Count, last);

        // The page holding what stands just before the first thing poured otherwise: where what follows it was decided.
        var page = -1;
        for (var at = 0; at < kept.Starts.Count; at++)
            if (kept.Starts[at].Placed && kept.Starts[at].Against(from) < 0) page = at;

        while (page > 0)
        {
            var start = kept.Starts[page];
            var block = start.Section < sections.Count ? kept.Sections[start.Section].Blocks[start.Block] : kept.Endnotes[start.Block];
            var above = start.Block > 0 ? (start.Section < sections.Count ? kept.Sections[start.Section].Blocks[start.Block - 1] : kept.Endnotes[start.Block - 1]) : null;

            // A page starting inside a paragraph is poured again from where the paragraph starts, since where it breaks turns on all of it; one starting
            // a block after a paragraph kept with it, from where that paragraph starts.
            var back = start.Item > 0 && block.Node is DocxParagraph ? (start.Section, start.Block, 0)
                     : start.Item == 0 && above?.Node is DocxParagraph { Look.KeepNext: true } ? (start.Section, start.Block - 1, 0)
                     : ((int, int, int)?)null;
            if (back is not { } to) break;

            var earlier = -1;
            for (var at = 0; at < page; at++)
                if (kept.Starts[at].Placed && kept.Starts[at].Against(to) <= 0) earlier = at;

            page = earlier;
        }

        return page > 0 ? (page, last) : null;
    }

    /// <summary>
    /// The first and the last of what <paramref name="now"/> pours otherwise than <paramref name="was"/> did — the rows of a table that are not the rows they
    /// were; the whole of any other block not laid as it was — or null where it pours all of it as it did.
    /// </summary>
    private static (int First, int Last)? Otherwise(DocxFlowBlock was, DocxFlowBlock now)
    {
        if (was.Table is { } then && now.Table is { } table && was.Node is DocxTable { HeaderRows: var heading } && now.Node is DocxTable { HeaderRows: var heads }
            && heading == heads && then.Rows.Count == table.Rows.Count)
        {
            var (first, last) = (-1, -1);
            for (var row = 0; row < table.Rows.Count; row++)
            {
                if (ReferenceEquals(then.Rows[row], table.Rows[row])) continue;

                if (first < 0) first = row;
                last = row;
            }

            return first < 0 ? null : (first, last);
        }

        return was.Table is null && now.Table is null && ReferenceEquals(was.Tree, now.Tree) ? null : (0, int.MaxValue);
    }

    // ── Pages and columns ───────────────────────────────────────────────────

    private void NewPage(DocxSection section, int sectionIndex, int number, bool first)
    {
        Close();

        // A page left holding nothing starts with what is about to be poured, though nothing of it was put down on it.
        if (_fresh) _starts[^1] = this.Start(placed: false);

        var page = new DocxPage(section, sectionIndex, number, first) { Poured = this };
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
        _starts.Add(default);
        _fresh = true;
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

    /// <summary>The blocks of <paramref name="section"/>, the <paramref name="index"/>th poured, from block <paramref name="fromBlock"/>'s line or row <paramref name="fromItem"/>.</summary>
    private void Flow(DocxFlowSection section, int index, int fromBlock = 0, int fromItem = 0)
    {
        DocxParagraph? above = fromBlock > 0 ? section.Blocks[fromBlock - 1].Node as DocxParagraph : null;
        for (var at = fromBlock; at < section.Blocks.Count && _joined is null; at++)
        {
            var block = section.Blocks[at];
            var below = at + 1 < section.Blocks.Count ? section.Blocks[at + 1] : null;
            _at = (index, at, 0);

            switch (block.Node)
            {
                case DocxParagraph paragraph:
                    Paragraph(block, paragraph, above, below);
                    above = paragraph;
                    break;

                case DocxTable table:
                    Table(block, table, at == fromBlock ? fromItem : 0);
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
            _at = (_at.Section, _at.Block, at);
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

            _at = (_at.Section, _at.Block, at);
            if (Placing()) return;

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
                _page.Notes.Add((null, separator.Tree, separator.Height, ColumnX, ColumnWidth));
                _page.Bottom -= separator.Height;
            }

            _page.Notes.Add((id, laid.Tree, laid.Height, ColumnX, ColumnWidth));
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

    /// <summary>The rows of <paramref name="block"/>, a table, from row <paramref name="from"/> — a page poured again starting inside the table heading with its heading rows.</summary>
    private void Table(DocxFlowBlock block, DocxTable table, int from = 0)
    {
        Close();

        var rows = block.Table!.Rows;
        if (from > 0)
        {
            _at = (_at.Section, _at.Block, from);
            if (Placing()) return;
            if (from >= table.HeaderRows) Headed(rows, table);
        }

        for (var at = from; at < rows.Count; at++)
        {
            _at = (_at.Section, _at.Block, at);
            var row = rows[at];
            if (row.Height + Noting(row.Tree) > Room && !AtTop)
            {
                Next();
                if (Placing()) return;

                // The rows heading the table head every page it runs onto — copies, standing for nothing written, so the caret stays in the first.
                if (at >= table.HeaderRows) Headed(rows, table);
            }

            if (Placing()) return;

            var placed = new DocxPlaced(row, block, new LayoutPoint(ColumnX, _y));
            _page!.Body.Add(placed);
            Anchors(placed, _y);
            Noted(row.Tree);
            _y += row.Height;
            _natural = false;
        }
    }

    /// <summary>Copies of a table's heading rows put down at the top of a page it runs onto.</summary>
    private void Headed(IReadOnlyList<DocxRowLaid> rows, DocxTable table)
    {
        for (var header = 0; header < table.HeaderRows && header < rows.Count; header++)
        {
            _page!.Body.Add(new DocxPlaced(new LayoutMount(Heading(rows[header].Tree)), new LayoutPoint(ColumnX, _y)));
            _y += rows[header].Height;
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
        if (Placing()) return;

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
