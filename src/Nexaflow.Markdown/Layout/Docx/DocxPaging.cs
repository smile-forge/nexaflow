using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// Pours a document's sections onto pages, as Word does: each block's lines or rows put down one under another in a column until it is full,
/// then the next column, then a new page — with each section starting where its kind says, a paragraph's space above and below it, a page
/// broken before a paragraph that asks, a paragraph kept with the next or kept whole, no line of a paragraph left alone at the top or bottom
/// of a page where it asks for that, a table's heading rows set again at the top of every page it runs onto, and the breaks written in the
/// text obeyed. Asked for what a reader reaches (<paramref name="asked"/>), it pours only until a page starts past it, every place it names
/// behind it, and never short of what the kept pouring poured — laying each block only as it comes to it (<see cref="DocxFlowBlock.LaidBy"/>);
/// the pages stand <paramref name="pageMargin"/> apart either side.
/// </summary>
internal sealed class DocxPaging(DocxTypesetting types, DocxBlockLaying blocks, string story, Func<DocxPage, bool, (LayoutTree Tree, double Height)?> margins, DocxNotesLaying notes,
                                 DocxPoured? kept = null, LayoutReach? asked = null, double pageMargin = 0)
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

    /// <summary>How many sections the body has: what is poured past them is the endnotes, which the pouring never stops in.</summary>
    private int _body;

    /// <summary>Where the pouring stopped, once its pages passed what the reader reaches — null where it poured on to the end.</summary>
    private (int Section, int Block)? _stopped;

    /// <summary>As far as the pouring pours, whatever the reader reaches: as far as the kept pouring poured.</summary>
    private (int Section, int Block) _fillTo;

    /// <summary>How tall the first of the pages poured stand, with the room round each, and how many that is.</summary>
    private double _tall;
    private int _measured;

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
    /// as one of them did, at the same place among the pages, after everything poured otherwise. Poured as far as a reader reaches, it stops before the
    /// first block of a page starting past the reach (<see cref="Enough"/>), and pours on from where a kept pouring stopped once the reader comes past it.
    /// </summary>
    public DocxPoured Pages(IReadOnlyList<DocxFlowSection> sections, IReadOnlyList<DocxFlowBlock> endnotes)
    {
        (_body, _fillTo) = (sections.Count, FillTo(kept, sections));

        var resumed = kept is not null ? this.Resumed(kept, sections, endnotes) : null;
        var (fromSection, fromBlock, fromItem) = (0, 0, 0);
        var pouredFrom = 0;

        if (resumed is { } resume)
        {
            // Nothing is poured otherwise: every page is the page it was.
            if (resume.Page >= kept!.Pages.Count) return new DocxPoured(kept.Pages, kept.Starts, sections, endnotes) { Stopped = kept.Stopped };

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
        for (var s = fromSection; s < sections.Count && _joined is null && _stopped is null; s++)
        {
            var section = sections[s].Section;
            var resuming = resumed is not null && s == fromSection;
            _at = (s, resuming ? fromBlock : 0, resuming ? fromItem : 0);

            // The section the pouring resumes in was begun on a page before.
            if (!resuming) number = this.Begun(section, s, number);

            Flow(sections[s], s, resuming ? fromBlock : 0, resuming ? fromItem : 0);
        }

        // The endnotes follow the document's text, on from where it ends.
        if (_joined is null && _stopped is null && endnotes.Count > 0 && sections.Count > 0)
        {
            var resuming = resumed is not null && fromSection == sections.Count;
            Flow(new DocxFlowSection(sections[^1].Section, [.. endnotes]), sections.Count, resuming ? fromBlock : 0, resuming ? fromItem : 0);
        }

        if (_joined is null)
        {
            Close();
            if (_page is null) NewPage(sections.Count > 0 ? sections[0].Section : DocxSection.Usual, 0, 1, first: true);
            // A page left holding nothing starts with what would be poured next: past the end, or where the pouring stopped.
            if (_fresh) _starts[^1] = _stopped is not null ? this.Start(placed: false) : this.Start(placed: false) with { Section = sections.Count + 1, Block = 0, Item = 0 };
        }

        for (var at = pouredFrom; at < (_joined ?? _pages.Count); at++) Aligned(_pages[at]);
        return new DocxPoured(_pages, _starts, sections, endnotes) { Stopped = _joined is null ? _stopped : kept!.Stopped };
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
    /// last thing poured otherwise. A kept pouring that stopped short of what the reader now reaches is poured on as though what it stopped at were poured
    /// otherwise. Every kept page where nothing is poured otherwise; null where everything is poured again: the sections or their blocks are more or fewer than
    /// kept, set otherwise, or the first page is the one to pour again from.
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
                if (this.Otherwise(was[b], now[b]) is not { } items) continue;

                first ??= (s, b, items.First);
                last = (s, b, items.Last);
            }
        }

        // Past where a kept pouring stopped there is no kept page to take, so nothing is taken from it on.
        if (kept.Stopped is { } stopped)
        {
            var poured = (stopped.Section, stopped.Block, 0);
            if (first is null && this.Covers(kept, sections, stopped)) return (kept.Pages.Count, last);
            if (first is not { } otherwise || poured.CompareTo(otherwise) < 0) first = poured;
            if (last.CompareTo((stopped.Section, stopped.Block, int.MaxValue)) < 0) last = (stopped.Section, stopped.Block, int.MaxValue);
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
    /// were; the whole of any other block not laid as it was — or null where it pours all of it as it did, or the kept pouring never came to it. A block the
    /// kept pouring laid is laid to be told, as the pouring would lay it.
    /// </summary>
    private (int First, int Last)? Otherwise(DocxFlowBlock was, DocxFlowBlock now)
    {
        if (ReferenceEquals(was, now) || !was.IsLaid) return null;

        now.LaidBy(blocks);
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

    /// <summary>
    /// Whether the kept pouring, stopped at <paramref name="stopped"/>, poured as far as the reader now reaches: the page it was filling when it stopped starts
    /// past the reach, and every place the reader names stands before the block it stopped at.
    /// </summary>
    private bool Covers(DocxPoured kept, IReadOnlyList<DocxFlowSection> sections, (int Section, int Block) stopped)
    {
        if (asked is null) return false;

        var top = pageMargin;
        for (var at = 0; at < kept.Pages.Count - 1; at++) top += kept.Pages[at].Stacked + (2 * pageMargin);
        if (top <= asked.Bottom) return false;

        var start = sections[stopped.Section].Blocks[stopped.Block].Start;
        foreach (var place in asked.Places)
            if (place >= start) return false;

        return true;
    }

    /// <summary>
    /// How far a pouring pours whatever the reader reaches: as far as the kept pouring did — the block it stopped at moved along by as many blocks as its
    /// section gained since — so pouring again never takes back pages a reader was shown; to the end where it poured every block, and nowhere for a first.
    /// </summary>
    private static (int Section, int Block) FillTo(DocxPoured? kept, IReadOnlyList<DocxFlowSection> sections)
    {
        if (kept is null) return (0, 0);
        if (kept.Stopped is not { } stopped) return (int.MaxValue, 0);
        if (kept.Sections.Count != sections.Count || stopped.Section >= sections.Count) return stopped;

        return (stopped.Section, Math.Max(stopped.Block + sections[stopped.Section].Blocks.Count - kept.Sections[stopped.Section].Blocks.Count, 0));
    }

    /// <summary>
    /// Whether the pouring has poured enough to stop before <paramref name="block"/>, block <paramref name="at"/> of section <paramref name="section"/>: asked
    /// for what a reader reaches, past what the kept pouring poured, with the page being filled starting below the reach and every place the reader names
    /// behind it. The endnotes are poured whole.
    /// </summary>
    private bool Enough(int section, int at, DocxFlowBlock block)
    {
        if (asked is null || section >= _body || (section, at).CompareTo(_fillTo) < 0 || _page is null || this.Top() <= asked.Bottom) return false;

        var start = block.Start;
        foreach (var place in asked.Places)
            if (place >= start) return false;

        return true;
    }

    /// <summary>Where the page being filled stands: below every page before it, each with the room round it.</summary>
    private double Top()
    {
        if (_measured > _pages.Count - 1) (_tall, _measured) = (0, 0);
        for (; _measured < _pages.Count - 1; _measured++) _tall += _pages[_measured].Stacked + (2 * pageMargin);

        return _tall + pageMargin;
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

        // What floats from the header and footer keeps the body's text off it.
        foreach (var anchor in DocxFloating.InMargins(page)) page.KeepOff(anchor);
        foreach (var margin in (ReadOnlySpan<(LayoutTree Tree, LayoutPoint At)?>)[page.Header, page.Footer])
            if (margin is var (tree, _))
                foreach (var keepOff in DocxFraming.KeepOffsOf(tree)) page.KeepOffs.Add((keepOff, keepOff));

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

    /// <summary>
    /// The blocks of <paramref name="section"/>, the <paramref name="index"/>th poured, from block <paramref name="fromBlock"/>'s line or row
    /// <paramref name="fromItem"/> — each laid as the pouring comes to it, one that lays as nothing passed over — stopping before a block once enough is
    /// poured (<see cref="Enough"/>).
    /// </summary>
    private void Flow(DocxFlowSection section, int index, int fromBlock = 0, int fromItem = 0)
    {
        DocxParagraph? above = fromBlock > 0 ? section.Blocks[fromBlock - 1].Node as DocxParagraph : null;
        for (var at = fromBlock; at < section.Blocks.Count && _joined is null; at++)
        {
            _at = (index, at, 0);
            if ((at > fromBlock || fromItem == 0) && this.Enough(index, at, section.Blocks[at]))
            {
                _stopped = (index, at);
                return;
            }

            var block = section.Blocks[at].LaidBy(blocks);
            if (block.LaysNothing) continue;

            var below = this.Below(section, at);
            switch (block.Node)
            {
                case DocxParagraph { Look.Frame: { DropCap: "drop" or "margin" } cap } paragraph when below?.Node is DocxParagraph:
                    if (!this.Dropped(block, cap, below)) Paragraph(block, paragraph, above, below);
                    above = null;
                    break;

                case DocxParagraph { Look.Frame: { DropCap: null or "none" } frame } paragraph:
                    // Paragraphs one after another framed alike stand in one frame.
                    var run = new List<DocxFlowBlock> { block };
                    while (at + 1 < section.Blocks.Count && section.Blocks[at + 1].LaidBy(blocks) is { Node: DocxParagraph { Look.Frame: { } next } } alike && Equals(next, frame))
                    {
                        run.Add(alike);
                        at++;
                    }

                    if (!this.Framed(run, frame))
                        foreach (var each in run) Paragraph(each, (DocxParagraph)each.Node, null, this.Below(section, at));

                    above = null;
                    break;

                case DocxParagraph paragraph:
                    Paragraph(block, paragraph, above, below);
                    above = paragraph;
                    break;

                case DocxTable table:
                    // A table floating among the text is anchored to the paragraph after it; with none to be anchored to, it is set in line.
                    if (table.Look.Placing is { } placing && this.AnchoredBelow(section, at)) this.Floated(block, table, placing, at == fromBlock ? fromItem : 0);
                    else Table(block, table, at == fromBlock ? fromItem : 0);
                    above = null;
                    break;

                default:
                    Whole(block);
                    above = null;
                    break;
            }
        }
    }

    /// <summary>The frames this pouring lays its framed paragraphs in.</summary>
    private readonly DocxFraming _framing = new(types, blocks);

    /// <summary>
    /// <paramref name="run"/>, paragraphs framed alike as <paramref name="frame"/> says, set apart in their frame on the page being filled: their lines put
    /// down where it stands, what it draws round them drawn behind the page's text, and the text after it kept off it — on to the next page first where it
    /// is anchored to the text, or set in line with it, and would run past the page's foot; one set in line taking its height among the text. False
    /// where it cannot be set, so they are set where they stand among the text.
    /// </summary>
    private bool Framed(List<DocxFlowBlock> run, DocxFrame frame)
    {
        Close();
        if (((DocxParagraph)run[0].Node).Look.PageBreakBefore == true && !AtTop) Next();

        var parts = run.ConvertAll(block => block.LaidFrom);
        if (_framing.Framed(parts, frame, _page!, (ColumnX, ColumnWidth), _y, story) is not { } framed) return false;

    var inLine = frame.YAlign == "inline";
        if ((inLine || frame.DownFrom == "text") && framed.Box.Bottom > _page!.Bottom && !AtTop)
        {
            Next();
            if (_framing.Framed(parts, frame, _page!, (ColumnX, ColumnWidth), _y, story) is not { } moved) return false;
            framed = moved;
        }

        this.PutDown(framed, run);

        // One set in line with the text takes its height among it, as a paragraph does.
        if (inLine)
        {
            _y = framed.Box.Bottom;
            _natural = false;
        }

        return true;
    }

    /// <summary>
    /// <paramref name="cap"/>, a drop cap's paragraph framed as <paramref name="frame"/> says, set beside the first lines of <paramref name="below"/>, the
    /// paragraph it drops into, as that paragraph is about to stand — so that paragraph's lines are set round it. False where it cannot be set.
    /// </summary>
    private bool Dropped(DocxFlowBlock cap, DocxFrame frame, DocxFlowBlock below)
    {
        Close();
        var lines = DocxBlockLaying.Lines(below.Tree!);
        if (lines.Count == 0) return false;

        var paragraph = (DocxParagraph)below.Node;
        var before = _natural && AtTop ? 0 : Before(paragraph, null, first: false, types.Facts.Settings);
        var top = _y + before;
        var first = lines[0];
        var stood = new DocxParagraphPlace(_y, before, After(paragraph, null)).Stood(first.Line.Tree, top, first.Height, first: true, last: lines.Count == 1);
        var baseline = stood - top + DocxBlockLaying.Baseline(first.Line.Tree);
        if (_framing.Dropped(cap.LaidFrom, frame, (ColumnX, ColumnWidth), top, first.Height, baseline, story) is not { } framed) return false;

        this.PutDown(framed, [cap]);
        return true;
    }

    /// <summary>What <paramref name="framed"/> lays of <paramref name="run"/>, put down on the page being filled, standing for what the pouring is about to pour.</summary>
    private void PutDown(DocxFramed framed, List<DocxFlowBlock> run)
    {
        if (Placing()) return;

        foreach (var (line, paragraph, at) in framed.Lines)
        {
            var placed = new DocxPlaced(line, run[paragraph], at);
            _page!.Body.Add(placed);
            Anchors(placed, at.Y);
            Noted(line.Tree);
        }

        if (framed.KeepOff is { } keepOff) _page!.KeepOffs.Add((run[0].Node, keepOff));
        if (_framing.Decorated(framed)) _page!.Behind.Add(build => _framing.Decorate(build, framed, default));
    }

    /// <summary>The first block after block <paramref name="at"/> of <paramref name="section"/> that lays as something, laid — or null where none does.</summary>
    private DocxFlowBlock? Below(DocxFlowSection section, int at)
    {
        for (var next = at + 1; next < section.Blocks.Count; next++)
            if (section.Blocks[next].LaidBy(blocks) is { LaysNothing: false } block) return block;

        return null;
    }

    /// <summary>
    /// The space before <paramref name="paragraph"/> that <paramref name="above"/> has not left already, in pixels: between two paragraphs stands the larger
    /// of the one's space after and the other's before, not both unless <paramref name="settings"/> say so, and none on a side whose paragraph asks for none between it and its like.
    /// </summary>
    public static double Before(DocxParagraph paragraph, DocxParagraph? above, bool first, DocxSettings settings)
    {
        var look = paragraph.Look;
        if (look.ContextualSpacing == true && above is not null && above.Look.Style == look.Style) return 0;

        var asked = look.BeforeAuto == true ? first ? 0 : DocxUnits.Dip(14) : DocxUnits.Dip(look.Before ?? 0);
        return above is null || settings.AddsParagraphSpacing ? asked : Math.Max(0, asked - After(above, paragraph));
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
        var laid = DocxBlockLaying.Lines(block.Tree!);
        var lines = laid;
        List<DocxResume>? resumes = null;
        var before = Before(paragraph, above, first: false, types.Facts.Settings);
        var after = After(paragraph, below?.Node as DocxParagraph);

        if (look.PageBreakBefore == true && !AtTop) Next();
        if (_natural && AtTop) before = 0;

        // Set round what floats beside it where it is about to stand — what it anchors itself among that — and set again where it moves on.
        var keptOff = new List<object>();
        void Around()
        {
            // What it anchors stands from above the space before it, and its lines are fitted round what floats there too, from the top of its room:
            // the space goes before its first line wherever that is moved to.
            this.KeepOffAnchored(block, _y + before, _y, keptOff);
            (lines, resumes) = this.Around(block, laid, _y, before);
        }

        void Moved()
        {
            _page!.Retract(keptOff);
            keptOff.Clear();
            Next();
            before = 0;
            Around();
        }

        Around();
        var whole = lines.Sum(line => line.Height);

        // Kept whole, or kept with what follows: moved to the next page where it would not fit here and would there.
        var needed = before + (look.KeepLines == true ? whole : lines.Count > 0 ? lines[0].Height : 0);
        if (look.KeepNext == true && below is not null) needed = before + whole + after + FirstOf(below, paragraph);
        if (!AtTop && needed > Room && needed <= _page!.Bottom - _page.Top) Moved();

        // A paragraph's first line is not left alone at the bottom of a page.
        if (look.WidowControl == true && lines.Count > 1 && !AtTop && before + lines[0].Height <= Room && before + lines[0].Height + lines[1].Height > Room) Moved();

        _y += before;
        var mark = (Lines: lines, Index: 0);
        var top = _y - before;

        // Where what of the paragraph stands on the page being filled is put down, for its lines to be drawn on whole pixels as Word draws them.
        var place = new DocxParagraphPlace(_y - before, before, after);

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
                }

                Decorate(paragraph, mark.Index, at, lines, closesBelow: false);
                Next();
                (lines, resumes) = this.Continued(block, lines, resumes, at);
                mark.Index = at;
                (line, _, height, breaks) = lines[at];
                top = _y;
                place = new DocxParagraphPlace(_y, 0, after);
            }

            _at = (_at.Section, _at.Block, at);
            if (Placing()) return;

            // Drawn where Word draws it, while where it falls — what it anchors, and what follows — goes on being measured exactly.
            var stood = place.Stood(line.Tree, _y, height, first: at == 0, last: at == lines.Count - 1);
            _page!.Body.Add(new DocxPlaced(line, block, new LayoutPoint(ColumnX, stood)));
            Numbered(look, line.Tree, stood);
            Anchors(new DocxPlaced(line, block, new LayoutPoint(ColumnX, _y)), top);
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

                if (at + 1 < lines.Count) (lines, resumes) = this.Continued(block, lines, resumes, at + 1);
                _natural = false;
                mark.Index = at + 1;
                place = new DocxParagraphPlace(_y, 0, after);
            }
        }

        Decorate(paragraph, mark.Index, lines.Count, lines, closesBelow: true);
        _y += after;
    }

    /// <summary>
    /// The lines of <paramref name="block"/>, a paragraph about to be put down <paramref name="top"/> down the page being filled: as it was laid where
    /// nothing floating on the page stands beside it, else set again round what does — with where each starts, where set again.
    /// </summary>
    private (List<(LayoutMount Line, double Top, double Height, string? Breaks)> Lines, List<DocxResume>? Resumes) Around(DocxFlowBlock block, List<(LayoutMount Line, double Top, double Height, string? Breaks)> laid, double top, double before)
    {
        var room = new DocxPageRoom(_page!.KeptOff, ColumnX, top, before);
        if (!room.Meets(ColumnWidth)) return (laid, null);

        return blocks.LinesAround(block, story, ColumnWidth, room, default) is { } set ? (set.Lines, set.Resumes) : (laid, null);
    }

    /// <summary>
    /// <paramref name="lines"/> of <paramref name="block"/> with those from <paramref name="at"/> on set again for the page the pouring just moved on to,
    /// from where line <paramref name="at"/> starts, where they were set round what floated on the page before or what floats on this one stands
    /// beside them; as they were otherwise.
    /// </summary>
    private (List<(LayoutMount Line, double Top, double Height, string? Breaks)> Lines, List<DocxResume>? Resumes) Continued(DocxFlowBlock block,
        List<(LayoutMount Line, double Top, double Height, string? Breaks)> lines, List<DocxResume>? resumes, int at)
    {
        var room = new DocxPageRoom(_page!.KeptOff, ColumnX, _y);
        if (resumes is null && !room.Meets(ColumnWidth)) return (lines, resumes);

        // Where the lines as laid start, found by setting them as laid.
        resumes ??= blocks.LinesAround(block, story, ColumnWidth, null, default)?.Resumes;
        if (resumes is null || resumes.Count != lines.Count || blocks.LinesAround(block, story, ColumnWidth, room, resumes[at]) is not { } rest) return (lines, resumes);

        return ([.. lines.Take(at), .. rest.Lines], [.. resumes.Take(at), .. rest.Resumes]);
    }

    /// <summary>
    /// Keeps text off what <paramref name="block"/>, a paragraph about to be put down <paramref name="top"/> down the page, anchors floating — before its
    /// own lines are set, so they are set round it, as Word sets them: each drawing placed as its anchor's line in the paragraph as laid says, where
    /// that line falls on this page. Each drawing it keeps text off for is noted onto <paramref name="keptOff"/>, so the paragraph moving on takes it along.
    /// </summary>
    private void KeepOffAnchored(DocxFlowBlock block, double linesTop, double paragraphTop, List<object> keptOff)
    {
        if (block.Tree is not { } tree || !DocxFloating.HoldsAnchors(tree)) return;

        _anchored.Clear();
        DocxFloating.Anchored(block.Mounted(), new LayoutPoint(ColumnX, linesTop), _anchored);
        foreach (var (part, drawing, line, x, cell) in _anchored)
            if (line.Y < _page!.Bottom && _page.KeepOff(new DocxAnchorAt(part, drawing, line.Y, paragraphTop, x, ColumnX, ColumnWidth, story, cell))) keptOff.Add(drawing);
    }

    /// <summary>The lines counted so far where the section numbers them, and whether any section before has.</summary>
    private int _lineNumber;
    private bool _numbered;

    /// <summary>
    /// Counts a line of the body just placed <paramref name="top"/> down the page, where its section numbers lines and its paragraph is not left out, and numbers it where the count
    /// is one the section shows: to the left of the column, the section's distance off, on the line's baseline. Tables, headers, footers, notes
    /// and text boxes are not counted, as Word counts them.
    /// </summary>
    private void Numbered(DocxParagraphLook look, LayoutTree line, double top)
    {
        if (_page!.Section.LineNumbers is not { } numbering || look.SuppressLineNumbers == true) return;

        _lineNumber++;
        if (_lineNumber % numbering.Every != 0) return;

        _page.Numbered.Add((_lineNumber.ToString(System.Globalization.CultureInfo.InvariantCulture),
                            new LayoutPoint(ColumnX - DocxUnits.Dip(numbering.Distance), top + DocxBlockLaying.Baseline(line))));
    }

    /// <summary>
    /// The drawings anchored in <paramref name="placed"/>, each where its anchor lands on the page — found through its mount, only where it anchors any — each
    /// keeping text off what follows it on the page where it does: a drawing anchored in a table's row placed on the page rather than in its cell.
    /// </summary>
    private void Anchors(DocxPlaced placed, double paragraphTop)
    {
        if (!DocxFloating.HoldsAnchors(placed.Tree)) return;

        _anchored.Clear();
        DocxFloating.Anchored(placed.Mount(), placed.At, _anchored);

        foreach (var (part, drawing, line, x, cell) in _anchored)
        {
            var anchor = new DocxAnchorAt(part, drawing, line.Y, paragraphTop, x, ColumnX, ColumnWidth, story, cell);
            _page!.Anchors.Add(anchor);
            if (placed.Row is null || !drawing.Placement.LayoutInCell) _page.KeepOff(anchor);
        }
    }

    /// <summary>The drawings anchored in the line being put down, gathered into one list for every line.</summary>
    private readonly List<(ContentPart Part, Nexaflow.Markdown.Docx.Drawing.DocxDrawing Drawing, LayoutPoint Line, double X, LayoutRect? Cell)> _anchored = [];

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
    private double FirstOf(DocxFlowBlock block, DocxParagraph? above)
    {
        if (block.Node is DocxParagraph paragraph)
        {
            var lines = DocxBlockLaying.Lines(block.Tree!);
            return Before(paragraph, above, first: false, types.Facts.Settings) + (lines.Count > 0 ? lines[0].Height : 0);
        }

        if (block.Table is { } table) return table.Rows.Count > 0 ? table.Rows[0].Height : 0;

        return block.Height;
    }

    /// <summary>
    /// <paramref name="block"/>, <paramref name="table"/> floating among the text as <paramref name="placing"/> says, set apart from it on the page being
    /// filled from its row <paramref name="from"/>: its rows put down where it stands, and the text round it kept off it. Where it is placed against the
    /// text and its first row would run past the body's foot it goes on to the next page first; a row past the foot of the body it stands in goes on to
    /// the next page, at the top of its body under the rows heading the table, and the paragraph it is anchored to with it — so a table taken up again
    /// part-way, a page starting in it, stands there too.
    /// </summary>
    private void Floated(DocxFlowBlock block, DocxTable table, DocxTablePlacing placing, int from)
    {
        Close();
        var rows = block.Table!.Rows;
        var laid = block.Table;
        _at = (_at.Section, _at.Block, from);

        var box = this.FloatingBox(table, placing, laid);
        var x = box.X - laid.X0;
        var top = from > 0 ? _y : box.Y;
        if (from == 0 && placing.VerticalAnchor is not ("page" or "margin") && rows.Count > 0 && top + rows[0].Height > _page!.Bottom && !AtTop)
        {
            Next();
            box = this.FloatingBox(table, placing, laid);
            (x, top) = (box.X - laid.X0, box.Y);
        }

        if (Placing()) return;
        var lift = Lift(top);
        if (from > 0 && from >= table.HeaderRows) top += Headed(rows, table, new LayoutPoint(x, top + lift));

        var (start, y) = (from > 0 ? _y : top, top);
        for (var at = from; at < rows.Count; at++)
        {
            _at = (_at.Section, _at.Block, at);
            // One standing in the bottom margin runs to the paper's foot; one in the body, to the body's.
            var foot = start < _page!.Bottom ? _page.Bottom : _page.Height;
            if (y + rows[at].Height > foot && y > start + 0.01)
            {
                _page.KeepOffs.Add((table, DocxTableFloating.KeepOff(placing, new LayoutRect(box.X, start, laid.TableWidth, y - start))));
                Next();
                if (Placing()) return;

                (start, y, lift) = (_y, _y, Lift(_y));
                if (at >= table.HeaderRows) y += Headed(rows, table, new LayoutPoint(x, y + lift));
            }

            var place = new LayoutPoint(x, y + lift);
            var placed = new DocxPlaced(rows[at], blocks.Stood(rows[at], place), block, place);
            _page!.Body.Add(placed);
            Anchors(placed, y);
            Noted(rows[at].Tree);
            y += rows[at].Height;
        }

        _page!.KeepOffs.Add((table, DocxTableFloating.KeepOff(placing, new LayoutRect(box.X, start, laid.TableWidth, y - start))));
    }

    /// <summary>
    /// Where on the page being filled <paramref name="table"/>, laid as <paramref name="laid"/>, floating as <paramref name="placing"/> says, stands: placed
    /// against the text from where the paragraph it is anchored to starts — below whatever floats across the whole column where the text has come to,
    /// as a line moves down past it — and moved down past each table floating before it on the page that it would stand over, where it may not.
    /// </summary>
    private LayoutRect FloatingBox(DocxTable table, DocxTablePlacing placing, DocxTableLaid laid)
    {
        var room = new List<(double Start, double End)>();
        var anchorTop = _y;
        for (var below = DocxWrapping.Free(_page!.KeptOff, anchorTop, anchorTop + 1, ColumnX, ColumnX + ColumnWidth, room);
             room.Count == 0 && below > anchorTop && !double.IsInfinity(below);
             below = DocxWrapping.Free(_page.KeptOff, anchorTop, anchorTop + 1, ColumnX, ColumnX + ColumnWidth, room))
            anchorTop = below;

        var box = DocxTableFloating.Box(placing, laid.TableWidth, laid.Height, _page, (ColumnX, ColumnWidth), anchorTop);

        // One offset across is indented and hangs from where it is offset to, as a table in line does from the text; one aligned stands where that puts it.
        if (placing.XAlign is null) box = new LayoutRect(box.X + laid.PastOffset, box.Y, box.Width, box.Height);
        if (table.Look.MayOverlap != false) return box;

        var floating = _page.KeepOffs.Where(kept => kept.Source is DocxTable).Select(kept => kept.KeepOff).ToList();
        return new LayoutRect(box.X, DocxWrapping.Past(floating, box.Y, box.Height, box.X, box.Right), box.Width, box.Height);
    }

    /// <summary>Whether the table floating at <paramref name="at"/> of <paramref name="section"/> has a paragraph after it to be anchored to — past any other table floating with it.</summary>
    private bool AnchoredBelow(DocxFlowSection section, int at)
    {
        for (var next = at + 1; next < section.Blocks.Count; next++)
        {
            var block = section.Blocks[next].LaidBy(blocks);
            if (block.LaysNothing || block.Node is DocxTable { Look.Placing: not null }) continue;

            return block.Node is DocxParagraph;
        }

        return false;
    }

    /// <summary>The rows of <paramref name="block"/>, a table, from row <paramref name="from"/> — a page poured again starting inside the table heading with its heading rows.</summary>
    private void Table(DocxFlowBlock block, DocxTable table, int from = 0)
    {
        Close();

    var rows = block.Table!.Rows;
    var lift = Lift(_y);
        var own = new HashSet<object>(ReferenceEqualityComparer.Instance);
        if (from > 0)
        {
            _at = (_at.Section, _at.Block, from);
            if (Placing()) return;
            lift = Lift(_y);
            if (from >= table.HeaderRows) _y += Headed(rows, table, new LayoutPoint(ColumnX, _y + lift));
        }

        for (var at = from; at < rows.Count; at++)
        {
            _at = (_at.Section, _at.Block, at);
            var row = rows[at];
            _y = this.PastKeptOff(row, own);
            if (row.Height + Noting(row.Tree) > Room && !AtTop)
            {
                Next();
                if (Placing()) return;

                // The rows heading the table head every page it runs onto — copies, standing for nothing written, so the caret stays in the first.
                lift = Lift(_y);
                if (at >= table.HeaderRows) _y += Headed(rows, table, new LayoutPoint(ColumnX, _y + lift));
                _y = this.PastKeptOff(row, own);
            }

            if (Placing()) return;

            var place = new LayoutPoint(ColumnX, _y + lift);
            var placed = new DocxPlaced(row, blocks.Stood(row, place), block, place);
            _page!.Body.Add(placed);
            var kept = _page.KeepOffs.Count;
            Anchors(placed, _y);
            for (var added = kept; added < _page.KeepOffs.Count; added++) own.Add(_page.KeepOffs[added].Source);
            Noted(row.Tree);
            _y += row.Height;
            _natural = false;
        }
    }

    /// <summary>How far down from <paramref name="y"/>, where what of a table a page holds starts, its rows are drawn: they are counted from a whole pixel, as a paragraph's lines are.</summary>
    private static double Lift(double y) => DocxStanding.Whole(y) - y;

    /// <summary>
    /// Where <paramref name="row"/> stands down the page being filled: where the pouring has come to, or below what floats there that it would meet —
    /// but for what its own table's rows float, <paramref name="own"/>, which Word sets the table over.
    /// </summary>
    private double PastKeptOff(DocxRowLaid row, HashSet<object> own)
    {
        var bounds = row.Tree.Root.Bounds;
        var keepOffs = own.Count == 0 ? _page!.KeptOff : _page!.KeepOffs.Where(kept => !own.Contains(kept.Source)).Select(kept => kept.KeepOff).ToList();
        return DocxWrapping.Past(keepOffs, _y, row.Height, ColumnX + bounds.X, ColumnX + bounds.Right);
    }

    /// <summary>
    /// The rows heading <paramref name="table"/> put down again from <paramref name="at"/> — copies, standing for nothing written, so the caret stays in
    /// the first — and how tall they come to.
    /// </summary>
    private double Headed(IReadOnlyList<DocxRowLaid> rows, DocxTable table, LayoutPoint at)
    {
        var tall = 0.0;
        for (var header = 0; header < table.HeaderRows && header < rows.Count; header++)
        {
            var place = new LayoutPoint(at.X, at.Y + tall);
            _page!.Body.Add(new DocxPlaced(new LayoutMount(Heading(blocks.Stood(rows[header], place))), place));
            tall += rows[header].Height;
        }

        return tall;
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

        var at = new LayoutPoint(ColumnX, _y);
        _page!.Body.Add(new DocxPlaced(new LayoutMount(blocks.Stood(block.Tree!, at)), block, at));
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

        var by = Math.Round(page.Section.VerticalAlign == "center" ? free / 2 : free);
        for (var at = 0; at < page.Body.Count; at++)
            page.Body[at] = page.Body[at] with { At = new LayoutPoint(page.Body[at].At.X, page.Body[at].At.Y + by) };
    }
}
