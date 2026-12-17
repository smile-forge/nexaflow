using System.Globalization;
using System.Runtime.InteropServices;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// Lays a Word document out as Word's print layout does: page after page, one under another with room round each as a PDF's pages are, each
/// page its section's paper with its margins, columns, header and footer, and the document's blocks poured onto the pages in order
/// (<see cref="DocxPaging"/>).
///
/// <para>
/// <b>A block that reads as it did is laid as it was.</b> Each paragraph and table of the body is laid on its own at its column's width — a
/// paragraph as its lines, a table as its rows (<see cref="DocxBlockLaying"/>) — and kept with the block (<see cref="LaidBlocks"/>), so a key
/// typed in one paragraph lays that paragraph, and the pages are poured again from what was kept.
/// </para>
/// <para>
/// <b>A page is drawn at its own size</b>, a point to every 96/72 device-independent pixels, and zooming it is the element's scale.
/// </para>
/// </summary>
public sealed class DocxBuilder(ContentReading reading, EditState state, LayoutStyle style, bool isReadOnly, ILayoutMedium medium, LayoutHost host)
    : ContentBuilder(reading, state, style, isReadOnly, medium, host)
{
    /// <summary>The room round every page, in device-independent pixels: twice it between two pages.</summary>
    private const double Margin = 8;

    private static readonly LayoutColor Paper = LayoutColor.Of(255, 255, 255);

    protected override Laid? Build()
    {
        if (Reading.Root.Node is not DocxDocument document) return null;

        var root = Reading.Root;
        var facts = document.Facts;
        var types = new DocxTypesetting(Medium, facts);
        // A text box's story is laid as any story is: what lays blocks is made after what it lays objects with, and asked for once it is.
        DocxBlockLaying? stories = null;
        var objects = new DocxObjects(types, this, (story, inPart, width) => stories!.Stacked(story, inPart, width, null));
        var laying = stories = new DocxBlockLaying(types, objects, Memory, IsReadOnly, this.BlockAsWritten);

        var head = -1;
        var tail = -1;
        // The body's head and tail found among the nodes: a part is made only for what is laid now, or put together on a page a reader reaches.
        var nodes = root.Node.Children;
        for (var at = 0; at < nodes.Count; at++)
        {
            if (nodes[at] is DocxBodyHead) head = at;
            else if (nodes[at] is DocxBodyTail) tail = at;
        }

        if (head < 0 || tail < head) return AsSource(Style.Says("Text.Docx.NoBody"));

        var main = ((DocxBodyHead)nodes[head]).Story;
        var sections = Sections(root, head, tail, ((DocxBodyTail)nodes[tail]).Section, main);

        // Pages are poured with each header's page number standing for the count of pages it cannot know yet, and their headers and
        // footers set again once the counts are known.
        var headers = new DocxMargins(root, facts, laying, main);
        var notes = new DocxNotesLaying(root, facts, laying, part => this.Where(part.Node, null).Is(part));
        var paging = new DocxPaging(types, laying, main, (page, header) => headers.Laid(page, header, sections, Placed(page)), notes, this.Refilling(head, tail),
                                    ReaderReach, Margin);
        var last = sections.Count > 0 ? sections[^1].Section : DocxSection.Usual;
        var poured = paging.Pages(sections, notes.Endnotes(root, DocxUnits.Dip(last.ColumnPlaces()[0].Width)));
        Memory?.Keep(typeof(DocxPoured), new DocxPoured(poured.Pages, poured.Starts, poured.Sections, poured.Endnotes) { Read = root.Node, Stopped = poured.Stopped });

        // Pages are poured, or kept from the pouring before, as far as the reader reaches, and the blocks after them leave room for about as many pages
        // as they come to, counted with them; only the pages the reader reaches are put together — a page kept holding what was laid from the reading it
        // was poured for, its notes laid again from this one.
        var pages = poured.Pages;
        // Only to what is read: what a reading that stopped has not read yet — the last thing before the tail — is the engine's to leave room for.
        var unpoured = PagesUnpoured(poured, root.ChildAt(tail - 1 > head && nodes[tail - 1].Kind == Kinds.Unreached ? tail - 1 : tail).Start);
        var count = pages.Count + unpoured;
        var seen = this.Seen(pages, headers, sections, notes, out var reached);

        var inSection = pages.GroupBy(page => page.SectionIndex).ToDictionary(group => group.Key, group => group.Count());
        for (var index = 0; index < pages.Count; index++)
        {
            if (!seen[index]) continue;

            var page = pages[index];
            var place = new DocxPlace(page.Number, page.Section.PageNumberFormat, count, page.SectionIndex + 1, inSection[page.SectionIndex]);
            if (page.Header is { } header && headers.Laid(page, true, sections, place) is { } again) page.Header = (again.Tree, header.At);
            if (page.Footer is { } footer && headers.Laid(page, false, sections, place) is { } below) page.Footer = (below.Tree, footer.At);
        }

        var paper = Background(nodes[head] as DocxBodyHead, facts, types);
        return Composed(root, pages, unpoured, paper, objects, types, seen, paging, notes) with { Reached = reached };
    }

    /// <summary>
    /// About how many pages the blocks a pouring stopped short of come to (<see cref="DocxPoured.Stopped"/>): the characters from the last page's first block on
    /// to <paramref name="end"/>, the body's end, at as many characters a page as the whole pages before it hold, less the last page itself — none where every
    /// block is poured.
    /// </summary>
    private static int PagesUnpoured(DocxPoured poured, int end)
    {
        if (poured.Stopped is not { } stopped || poured.Pages is not { Count: > 0 } pages || poured.Sections.FirstOrDefault(section => section.Blocks.Count > 0) is not { } opening)
            return 0;

        var first = opening.Blocks[0].Start;
        var (whole, from) = (pages.Count - 1, first);
        if (whole > 0 && FirstBlockOn(pages[^1]) is { } start) from = start;
        if (from <= first) (whole, from) = (pages.Count, poured.Sections[stopped.Section].Blocks[stopped.Block].Start);

        var perPage = Math.Max(from - first, 1) / (double)whole;
        return Math.Max((int)Math.Ceiling((end - from) / perPage) - (pages.Count - whole), 0);

        static int? FirstBlockOn(DocxPage page)
        {
            foreach (var placed in page.Body)
                if (placed.Block is { } block) return block.Start;

            return null;
        }
    }

    /// <summary>
    /// <paramref name="block"/>, which could not be set, shown as written <paramref name="room"/> wide with why beneath it — as content that cannot be
    /// set is shown (<see cref="ContentBuilder.AsSource(string)"/>), but costing only the block.
    /// </summary>
    private (LayoutTree Tree, double Height) BlockAsWritten(ContentPart block, double room, Exception error)
    {
        var characters = Characters;
        var reason = string.Format(CultureInfo.CurrentCulture, Style.Says("Text.Content.CouldNotSet"), error.Message);
        var laid = SourceShown.Lay(block, [(block, reason)], Medium, characters.Face, characters.Size, characters.Ink, Style, room);
        return (laid.Tree, laid.Height);
    }

    /// <summary>The document being laid, read and worked over — its parts its children — for what draws a part of it from another part.</summary>
    internal ContentPart Document => Reading.Root;

    /// <summary>Unreadable source shown in a monospaced face, so it reads as the markup it is.</summary>
    protected override LayoutCharacters Characters => new(Style.Face("Cascadia Code, Consolas, monospace"), 13, Style.Text);

    /// <summary>A page is drawn at its own size, whatever room it lands in.</summary>
    protected override double Within(double room) => double.PositiveInfinity;

    /// <summary>
    /// The body's blocks, each to be laid at its section's column's width once the pouring comes to it, gathered into the sections they end — read as
    /// nodes, and a block kept from the laying before put down as it was laid: only the blocks laid now are found as parts of the reading. Each block's place in the reading is kept by
    /// the block (<see cref="Where"/>), standing in the body (<see cref="DocxBodyAt"/>), so a page kept from a pouring before finds what it holds. Where
    /// this reading was made from the one laid before by changes within the body's blocks, the sections laid then are followed through them
    /// (<see cref="SectionsFollowed"/>), and only the blocks written in are laid.
    /// </summary>
    private List<DocxFlowSection> Sections(ContentPart root, int head, int tail, DocxSection last, string main)
    {
        var body = this.Body(root);
        return this.SectionsFollowed(root, head, tail, last, main, body) ?? this.SectionsLaid(root, head, tail, last, main, body);
    }

    /// <summary>The body, said to stand in <paramref name="root"/>: kept from one laying to the next, so every block standing in it follows it there.</summary>
    private DocxBodyAt Body(ContentPart root)
    {
        if (Memory?.Recalled<DocxBodyAt>(typeof(DocxBodyAt)) is not { } body)
        {
            body = new DocxBodyAt();
            Memory?.Keep(typeof(DocxBodyAt), body);
        }

        body.Root = root;
        return body;
    }

    /// <summary>Every block of the body, taken as it was laid or to be laid when it is poured, gathered into the sections they end.</summary>
    private List<DocxFlowSection> SectionsLaid(ContentPart root, int head, int tail, DocxSection last, string main, DocxBodyAt body)
    {
        var nodes = root.Node.Children;

        // Which section each block is in is said by the paragraph ending it, so the sections are found before anything is laid.
        var ends = new List<(int Upto, DocxSection Section)>();
        for (var at = head + 1; at < tail; at++)
            if (nodes[at] is DocxParagraph { Section: { } ending }) ends.Add((at, ending));
        ends.Add((tail - 1, last));

        var kept = LaidBlocks.Of(root);
        var sections = new List<DocxFlowSection>(ends.Count);
        var from = head + 1;

        foreach (var (upto, section) in ends)
        {
            var width = ColumnWidth(section);
            var blocks = new List<DocxFlowBlock>();

            for (var at = from; at <= upto; at++)
                if (this.FlowBlock(root, body, at, width, main, kept) is { } block) blocks.Add(block);

            sections.Add(new DocxFlowSection(section, blocks));
            from = upto + 1;
        }

        return sections;
    }

    /// <summary>
    /// The sections laid before, followed through the change that made this reading: the blocks it wrote in laid and spliced into their section where the
    /// blocks it took out stood, every other block the very block it was, and those after a change that grew or shrank the body moved along — or null where
    /// nothing laid before can be followed, or the change could move where a section ends: a section is ended by its last paragraph, and one written in
    /// or taken out lays every section again.
    /// </summary>
    private List<DocxFlowSection>? SectionsFollowed(ContentPart root, int head, int tail, DocxSection last, string main, DocxBodyAt body)
    {
        if (this.Refilling(head, tail) is not { Sections: { Count: > 0 } before } kept || !Equals(before[^1].Section, last)) return null;

        // Laid again for a reader who moved, nothing written: the sections are the very sections poured before.
        if (ReferenceEquals(kept.Read, root.Node)) return [.. before];

        if (Reading.Change is not { } change) return null;

        // Each section but the last ends with the paragraph ending it, so which section a place among the body's parts is in is said by the blocks.
        for (var s = 0; s < before.Count - 1; s++)
            if (before[s].Blocks is not { Count: > 0 } held || held[^1].Node is not DocxParagraph { Section: not null }) return null;

        var (nodes, was) = (root.Node.Children, change.Before.Children);
        var laid = LaidBlocks.Of(root);
        var sections = new List<DocxFlowSection>(before);
        var grown = 0;

        foreach (var reached in change.Children)
        {
            if (reached.At <= head)
            {
                if (reached.Inserted != reached.Removed) return null;
                continue;
            }

            if (reached.At >= tail) continue;

            var stood = reached.At - grown;
            for (var at = stood; at < stood + reached.Removed; at++)
                if (was[at] is DocxParagraph { Section: not null }) return null;
            for (var at = reached.At; at < reached.At + reached.Inserted; at++)
                if (nodes[at] is DocxParagraph { Section: not null }) return null;

            // The section it falls in, and where among its blocks: every block before it already stands where it now stands.
            var s = 0;
            while (s < sections.Count - 1 && sections[s].Blocks[^1].Where.Index < reached.At) s++;

            var (section, blocks) = (sections[s].Section, sections[s].Blocks);
            var first = FirstFrom(blocks, reached.At);
            var removed = 0;
            while (first + removed < blocks.Count && blocks[first + removed].Where.Index < reached.At + reached.Removed) removed++;

            var width = ColumnWidth(section);
            var made = new List<DocxFlowBlock>(reached.Inserted);
            for (var at = reached.At; at < reached.At + reached.Inserted; at++)
                if (this.FlowBlock(root, body, at, width, main, laid) is { } block) made.Add(block);

            sections[s] = sections[s] with { Blocks = blocks.Spliced(first, removed, CollectionsMarshal.AsSpan(made)) };

            // What the change grew or shrank the body by moves every block after it along.
            var by = reached.Inserted - reached.Removed;
            if (by != 0)
            {
                for (var after = s; after < sections.Count; after++)
                {
                    var moving = sections[after].Blocks;
                    for (var at = after == s ? first + made.Count : 0; at < moving.Count; at++) moving[at].Where.MovedBy(by);
                }
            }

            grown += by;
        }

        if (!ReferenceEquals(sections[^1].Section, last)) sections[^1] = sections[^1] with { Section = last };
        return sections;
    }

    /// <summary>Where among <paramref name="blocks"/> the first standing at <paramref name="at"/> among the body's parts or past it is — their count where none is.</summary>
    private static int FirstFrom(ContentList<DocxFlowBlock> blocks, int at)
    {
        var (low, high) = (0, blocks.Count);
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            if (blocks[middle].Where.Index < at) low = middle + 1;
            else high = middle;
        }

        return low;
    }

    /// <summary>How wide <paramref name="section"/>'s first column is: what its blocks are laid at.</summary>
    private static double ColumnWidth(DocxSection section) =>
        section.ColumnPlaces().Select(column => DocxUnits.Dip(column.Width)).DefaultIfEmpty(DocxUnits.Dip(section.TextWidth)).First();

    /// <summary>
    /// The block at <paramref name="at"/> among the body's parts, at <paramref name="width"/>: put down as it was laid where its place among the blocks
    /// kept that laying, and otherwise to be laid once the pouring comes to it — or null for a part that lays as no block.
    /// </summary>
    private DocxFlowBlock? FlowBlock(ContentPart root, DocxBodyAt body, int at, double width, string main, LaidBlocks? kept)
    {
        var node = root.Node.Children[at];
        if (node.IsDerived || node.Role == Roles.Trivia || !DocxBlockLaying.MayLay(node)) return null;

        var (was, within) = this.Changed(at);
        var where = this.Where(node, was).Stands(body, at);

        if (node is not DocxTable && kept?.For(at) is { Last: { } laidBefore } && laidBefore.Room == width && laidBefore.IsReadOnly == IsReadOnly)
            return new DocxFlowBlock(where, node, laidBefore.Part, laidBefore.Tree, laidBefore.Height);

        return new DocxFlowBlock(where, node, new DocxFlowLaying(main, width, IsReadOnly, node is DocxTable ? null : kept?.For(at), was, within));
    }

    /// <summary>
    /// Where <paramref name="node"/>, a block, stands in the reading being laid — kept by the block from one laying to the next, and taken over from the block
    /// it stands for, <paramref name="was"/>, where it was written in — so what a page kept from a laying before put down for it is found as it now reads.
    /// </summary>
    private DocxBlockAt Where(ContentNode node, ContentNode? was)
    {
        if (Memory is not { } memory) return new DocxBlockAt();
        if (memory.Recalled<DocxBlockAt>(typeof(DocxBlockAt), node) is { } where) return where;

        where = (was is not null ? memory.Recalled<DocxBlockAt>(typeof(DocxBlockAt), was) : null) ?? new DocxBlockAt();
        memory.Keep(typeof(DocxBlockAt), node, where);
        return where;
    }

    /// <summary>
    /// The pouring kept from the laying before, where this reading was made from that one's by changes within the body's blocks alone — the tail gathered again
    /// behind them, and what is hung on the document made again, as every reading's are — and none otherwise, every page then poured again.
    /// </summary>
    private DocxPoured? Refilling(int head, int tail)
    {
        if (Memory?.Recalled<DocxPoured>(typeof(DocxPoured)) is not { } kept) return null;

        // Laid again for a reader who moved, nothing written: the pouring before is this reading's own.
        if (ReferenceEquals(kept.Read, Reading.Root.Node)) return kept;

        if (Reading.Change is not { } change || !ReferenceEquals(kept.Read, change.Before)) return null;

        var nodes = Reading.Root.Node.Children;
        foreach (var reached in change.Children)
        {
            if (reached.At < nodes.Count && nodes[reached.At].IsDerived) continue;
            if (reached.At == tail && reached.Within is null && reached.Removed == 1 && reached.Inserted == 1) continue;
            if (reached.Within is null || reached.At <= head || reached.At >= tail) return null;
        }

        return kept;
    }

    /// <summary>Where <paramref name="page"/> stands among the pages, as its header and footer say it while it is poured: the count of pages not known yet.</summary>
    private static DocxPlace Placed(DocxPage page) => new(page.Number, page.Section.PageNumberFormat, page.Number, page.SectionIndex + 1, page.Number);

    /// <summary><paramref name="page"/>, kept from a pouring before: its footnotes laid again from the reading being laid, standing where they stood.</summary>
    private static void Renoted(DocxPage page, DocxNotesLaying notes)
    {
        for (var at = 0; at < page.Notes.Count; at++)
        {
            var (id, _, height, x, width) = page.Notes[at];
            if ((id is null ? notes.Separator(width) : notes.Footnote(id, width)) is { } laid) page.Notes[at] = (id, laid.Tree, height, x, width);
        }
    }

    /// <summary>
    /// The drawings floating on <paramref name="page"/>, a page kept from a pouring before, each named by its part as the reading being laid has it: found
    /// again through what its body puts down, in the order they were found when it was poured.
    /// </summary>
    private static void Reanchored(DocxPage page)
    {
        var found = new List<(ContentPart Part, Nexaflow.Markdown.Docx.Drawing.DocxDrawing Drawing, LayoutPoint Line, double X, LayoutRect? Cell)>();
        foreach (var placed in page.Body)
            if (DocxFloating.HoldsAnchors(placed.Tree)) DocxFloating.Anchored(placed.Mount(), placed.At, found);

        if (found.Count != page.Anchors.Count) return;

        for (var at = 0; at < found.Count; at++) page.Anchors[at] = page.Anchors[at] with { Part = found[at].Part };
    }

    /// <summary>
    /// What the document's part at <paramref name="at"/> stood for in the reading laid before, and what changed within it — where this reading says it was
    /// made from that one and only that changed in the part; nothing otherwise.
    /// </summary>
    private (ContentNode? Was, IReadOnlyList<ChildChange>? Within) Changed(int at)
    {
        if (Reading.Change is not { } change || SyntaxChange.At(change.Children, at)?.Within is not { } within) return (null, null);

        var stood = SyntaxChange.Was(change.Children, at);
        return stood < 0 ? (null, null) : (change.Before.Children[stood], within);
    }

    /// <summary>The colour of the paper: white, or the document's background where its settings say to draw it.</summary>
    private static LayoutInk Background(DocxBodyHead? head, DocxFacts facts, DocxTypesetting types)
    {
        if (facts.Settings.DisplayBackground && head?.Background is { } background && facts.Theme.Resolved(DocxColor.Of(background, "color")) is { } rgb)
            return types.Ink(rgb);

        return types.Ink(0xFF000000 | ((uint)Paper.R << 16) | ((uint)Paper.G << 8) | Paper.B);
    }

    /// <summary>
    /// Every drawing floating on <paramref name="page"/> — anchored in its body, or in its header or footer, which stand on every page they head —
    /// with where it stands, in the order they are stacked.
    /// </summary>
    private static List<(DocxAnchorAt Anchor, LayoutRect Box)> Floating(DocxPage page)
    {
        var anchors = new List<DocxAnchorAt>(page.Anchors);
        anchors.AddRange(DocxFloating.InMargins(page));
        return [.. anchors.OrderBy(anchor => anchor.Drawing.Placement.Order).Select(anchor => (anchor, page.Placed(anchor)))];
    }

    /// <summary>
    /// Every page one under another, each at its own size on its paper, with room round it — put down a run of pages at a time, a run the reader reaches
    /// none of mounted as it was put down before (<see cref="PageRuns"/>).
    /// </summary>
    private Laid Composed(ContentPart root, IReadOnlyList<DocxPage> pages, int unpoured, LayoutInk paper, DocxObjects objects, DocxTypesetting types, bool[] seen,
                          DocxPaging paging, DocxNotesLaying notes)
    {
        var tops = new double[pages.Count];
        var (wide, tall) = (0.0, 0.0);
        for (var index = 0; index < pages.Count; index++)
        {
            tops[index] = tall + Margin;
            wide = Math.Max(wide, pages[index].Width + (2 * Margin));
            tall += pages[index].Height + (2 * Margin);
        }

        // The pages not poured stand as tall as the last poured.
        if (unpoured > 0) tall += unpoured * (pages[^1].Height + (2 * Margin));

        var build = new LayoutBuilder(Medium, (pages.Count / PageRuns.RunLength) + 2);
        // The pages stand for the whole document: what is picked out anywhere in it is a stretch of it, and nothing past it.
        build.Open(DocxPieceKinds.Pages, root, stops: LayoutStops.None);

        var runs = Memory?.Recalled<PageRuns>(typeof(PageRuns)) ?? new PageRuns();
        Memory?.Keep(typeof(PageRuns), runs);
        runs.PutDown(build, Medium, pages.Count, index => new PageRuns.Standing(pages[index], tops[index], seen[index], Pieces(pages[index], seen[index])), paper.Color,
                     (into, index, top) => this.PageLaid(into, pages[index], top, paper, objects, types, seen[index], paging, notes));

        build.Close();
        return new Laid(build.Seal(), wide, tall, []);
    }

    /// <summary>
    /// <paramref name="page"/> laid into <paramref name="build"/>, its top <paramref name="top"/> down: its sheet of paper, and — where the reader reaches it —
    /// everything it holds; a page they do not reach is its sheet alone, put together when they come to it.
    /// </summary>
    private void PageLaid(LayoutBuilder build, DocxPage page, double top, LayoutInk paper, DocxObjects objects, DocxTypesetting types, bool seen, DocxPaging paging,
                          DocxNotesLaying notes)
    {
        var sheet = new LayoutRect(0, 0, page.Width, page.Height);
        build.Open(DocxPieceKinds.Page, null, new LayoutPoint(Margin, top), LayoutStops.None, paints: new LayoutPaint(Clip: Medium.Rectangle(sheet)));
        build.PageOn(sheet);
        build.Draw(new WashMark(sheet, paper));

        if (!seen)
        {
            build.Covers(sheet);
            build.Close();
            return;
        }

        if (page.Behind.Count > 0)
        {
            build.Open(DocxPieceKinds.Decoration, stops: LayoutStops.None);
            foreach (var draw in page.Behind) draw(build);
            build.Close();
        }

        // What floats among the text is stacked by its order: what stands behind the text under it, the rest over it — on a page kept from a
        // pouring before, each found again as this reading has it.
        if (!ReferenceEquals(page.Poured, paging))
        {
            Renoted(page, notes);
            if (page.Anchors.Count > 0) Reanchored(page);
        }
        var floating = Floating(page);
        foreach (var (anchor, box) in floating.Where(placed => placed.Anchor.Drawing.Placement.Behind))
            objects.Placed(build, anchor.Part, anchor.Drawing, box, anchor.InPart);

        if (page.Header is { } header) build.Mount(new LayoutMount(header.Tree), header.At);
        foreach (var placed in page.Body) build.Mount(placed.Mount(), placed.At);
        if (page.Footer is { } footer) build.Mount(new LayoutMount(footer.Tree), footer.At);

        // The lines' numbers, in the document's line-number style, each ending where its section says.
        if (page.Numbered.Count > 0)
        {
            var type = types.Type(types.Facts.Styles.Run(new DocxRunLook { Style = "LineNumber" }, null, null), DocxScript.Ascii);
            foreach (var (number, at) in page.Numbered)
            {
                var glyphs = Medium.Shape(number, type.Face, type.Size, type.Ink);
                build.Draw(new TextMark(glyphs, new LayoutPoint(at.X - glyphs.Width, at.Y - glyphs.Baseline), type.Ink));
            }
        }

        // The footnotes, from where the body ends, one under another.
        var noteAt = page.Bottom;
        foreach (var (_, tree, height, x, _) in page.Notes)
        {
            build.Mount(new LayoutMount(tree), new LayoutPoint(x, noteAt));
            noteAt += height;
        }

        foreach (var (anchor, box) in floating.Where(placed => !placed.Anchor.Drawing.Placement.Behind))
            objects.Placed(build, anchor.Part, anchor.Drawing, box, anchor.InPart);

        build.Covers(sheet);
        build.Close();
    }

    /// <summary>About how many pieces laying <paramref name="page"/> puts down: its sheet, and — put together — a mount for everything it holds.</summary>
    private static int Pieces(DocxPage page, bool seen) =>
        seen ? 8 + page.Body.Count + page.Notes.Count + (2 * page.Anchors.Count) + page.Behind.Count : 2;

    /// <summary>
    /// Which of <paramref name="pages"/> are put together where the reader's reach is asked (<see cref="ContentBuilder.ReaderReach"/>): every
    /// page the stretch of the page it asks for reaches, and the one holding each place it asks for — the caret, each end of what is picked out,
    /// where the reader went — and, in <paramref name="reached"/>, what that lays: the stretch of the page, and what the pages put together draw.
    /// Every page, and nothing said, where nothing is asked — a picture of the whole document, to print or to keep.
    /// </summary>
    private bool[] Seen(IReadOnlyList<DocxPage> pages, DocxMargins headers, IReadOnlyList<DocxFlowSection> sections, DocxNotesLaying notes, out LayoutReached? reached)
    {
        var seen = new bool[pages.Count];
        reached = null;
        if (ReaderReach is not { } reach)
        {
            Array.Fill(seen, true);
            return seen;
        }

        var held = new List<(int Start, int End)>[pages.Count];
        var (top, bottom) = (double.PositiveInfinity, double.NegativeInfinity);
        var tall = 0.0;
        for (var index = 0; index < pages.Count; index++)
        {
            held[index] = Held(pages[index], headers, sections, notes);
            var (from, to) = (tall, tall + pages[index].Height + (2 * Margin));
            if (from < reach.Bottom && to > reach.Top)
            {
                seen[index] = true;
                (top, bottom) = (Math.Min(top, from), Math.Max(bottom, to));
            }

            tall = to;
        }

        // A place no page draws — in a part of the package nothing shows, before the body or after it — is reached all the same: laying again lays it nowhere.
        var nowhere = new List<(int Start, int End)>();
        foreach (var place in reach.Places)
                {
                    var drawn = false;
                    for (var index = 0; index < pages.Count && !drawn; index++)
                        if (held[index].Exists(span => place >= span.Start && place <= span.End)) (seen[index], drawn) = (true, true);

                    if (!drawn) nowhere.Add((place, place));
                }

        var stretches = new List<(int Start, int End)>();
        foreach (var span in Enumerable.Range(0, pages.Count).Where(index => seen[index]).SelectMany(index => held[index]).Concat(nowhere).OrderBy(span => span.Start))
            if (stretches.Count > 0 && span.Start <= stretches[^1].End) stretches[^1] = (stretches[^1].Start, Math.Max(stretches[^1].End, span.End));
            else stretches.Add(span);

        reached = top <= bottom ? new LayoutReached(top, bottom, stretches) : new LayoutReached(reach.Top, reach.Top, stretches);
        return seen;
    }

    /// <summary>
    /// The stretches of the reading <paramref name="page"/> holds: from what its body puts down first to what it puts down last, its header's story and its
    /// footer's, and each of its footnotes — each found without restating what the page holds (<see cref="Spanned"/>).
    /// </summary>
    private static List<(int Start, int End)> Held(DocxPage page, DocxMargins headers, IReadOnlyList<DocxFlowSection> sections, DocxNotesLaying notes)
    {
        var held = new List<(int Start, int End)>();

        (int Start, int End)? from = null, to = null;
        for (var at = 0; at < page.Body.Count && from is null; at++) from = Spanned(page.Body[at], first: true);
        for (var at = page.Body.Count - 1; at >= 0 && to is null; at--) to = Spanned(page.Body[at], first: false);
        if (from is { } first && to is { } last) held.Add((Math.Min(first.Start, last.Start), Math.Max(first.End, last.End)));

        if (page.Header is not null && headers.Span(page, true, sections) is { } over) held.Add(over);
        if (page.Footer is not null && headers.Span(page, false, sections) is { } under) held.Add(under);
        foreach (var (id, _, _, _, _) in page.Notes)
            if (notes.Span(id) is { } note) held.Add(note);

        return held;
    }

    /// <summary>
    /// The stretch of the reading what <paramref name="placed"/> draws first — or, where not <paramref name="first"/>, last — stands for: the part its tree names,
    /// as laid, moved along by how far what it was laid from now stands from where it stood — so no part of the reading is made for a page no reader reaches.
    /// Null where it draws nothing standing for anything written, a heading row's copy.
    /// </summary>
    private static (int Start, int End)? Spanned(DocxPlaced placed, bool first)
    {
        if (placed.Row is { } row && placed.Block is { } table)
        {
            if (row.At < 0) return Drawn(placed.Mount(), first) is { } restated ? (restated.Start, restated.End()) : null;

            var by = table.Part.ChildSpan(row.At).Start - row.Part.Start;
            return Drawn(new LayoutMount(row.Tree), first) is { } part ? (part.Start + by, part.End() + by) : null;
        }

        if (placed.Block is { } block)
        {
            var by = block.Start - block.LaidFrom.Start;
            return Drawn(placed.Laid ?? new LayoutMount(block.Tree!), first) is { } part ? (part.Start + by, part.End() + by) : null;
        }

        return placed.Laid is { } plain && Drawn(plain, first) is { } drawn ? (drawn.Start, drawn.End()) : null;
    }

    /// <summary>
    /// The first — or the last — part what <paramref name="mount"/> puts down draws, as it stands now: through every mount on the way down, then
    /// <paramref name="mount"/>. Null where it draws nothing written.
    /// </summary>
    private static ISourcePart? Drawn(LayoutMount mount, bool first)
    {
        var tree = mount.Tree;
        for (var step = 0; step < tree.Count; step++)
        {
            var piece = first ? step : tree.Count - 1 - step;
            if (tree.MountOf(piece) is { } inner)
            {
                if (Drawn(inner, first) is { } found) return mount.Restated(found);
                continue;
            }

            if (tree.PartOf(piece) is { } part) return mount.Restated(part);
        }

        return null;
    }
}

/// <summary>
/// The headers and footers of a document's pages: which of a section's a page takes — its first page's, an even page's, or its usual one —
/// each a section does not name taken from the section before it, as Word takes them; each laid at the width of its section's text, and
/// laid again for each page where it shows a field worked out where it is laid — the page's number.
/// </summary>
internal sealed class DocxMargins(ContentPart root, DocxFacts facts, DocxBlockLaying laying, string main)
{
    private readonly Dictionary<(string Part, double Width, DocxPlace? Place, DocxSection? Section, bool Even), (LayoutTree, double)?> _laid = [];
    private readonly Dictionary<string, (ContentPart? Story, bool Dynamic, bool Framed)> _stories = new(StringComparer.OrdinalIgnoreCase);
    private readonly DocxFraming _framing = new(laying.Types, laying);
    /// <summary>
    /// The header — or, where not <paramref name="header"/>, the footer — <paramref name="page"/> takes, laid as it is at <paramref name="place"/>. One holding a
    /// frame is laid for the page's section and whether the page is even, since where a frame stands on the page turns on them.
    /// </summary>
    public (LayoutTree Tree, double Height)? Laid(DocxPage page, bool header, IReadOnlyList<DocxFlowSection> sections, DocxPlace place)
    {
        if (this.Taken(page, header, sections) is not { } taken) return null;

        var width = DocxUnits.Dip(page.Section.TextWidth);
        var key = (taken.Name, width, taken.Dynamic ? place : null, taken.Framed ? page.Section : null, taken.Framed && page.Number % 2 == 0);
        if (_laid.TryGetValue(key, out var known)) return known;

        return _laid[key] = Lay(taken.Story, taken.Name, width, place, page, header);
    }

    /// <summary>Where the story <paramref name="page"/> takes as its header — or, where not <paramref name="header"/>, its footer — stands in the reading, or null.</summary>
    public (int Start, int End)? Span(DocxPage page, bool header, IReadOnlyList<DocxFlowSection> sections) =>
        this.Taken(page, header, sections) is { } taken ? (taken.Story.Start, taken.Story.End) : null;

    /// <summary>
    /// The story <paramref name="page"/> takes as its header — or its footer — its part's name, and whether it shows a field worked out where it is laid: its
    /// first page's, an even page's or its usual one, named by its section or taken from the section before. Null where none is named.
    /// </summary>
    private (ContentPart Story, string Name, bool Dynamic, bool Framed)? Taken(DocxPage page, bool header, IReadOnlyList<DocxFlowSection> sections)
    {
        var kind = page.FirstOfSection && page.Section.TitlePage ? "first"
                 : facts.Settings.EvenAndOddHeaders && page.Number % 2 == 0 ? "even"
                 : "default";

        // A section names its own, or takes the one the section before it took.
        string? id = null;
        for (var s = page.SectionIndex; s >= 0 && id is null; s--)
        {
            var named = header ? sections[s].Section.Headers : sections[s].Section.Footers;
            if (named.TryGetValue(kind, out var found)) id = found;
        }

        if (id is null || facts.RelationshipsOf(main)[id] is not { External: false } relationship) return null;

        var (story, dynamic, framed) = Story(relationship.Target);
        return story is null ? null : (story, relationship.Target, dynamic, framed);
    }

    /// <summary>
    /// The story of the part named <paramref name="name"/> — its <c>w:hdr</c> or <c>w:ftr</c> — whether it shows a field worked out where it is laid, and
    /// whether it sets a paragraph in a frame.
    /// </summary>
    private (ContentPart? Story, bool Dynamic, bool Framed) Story(string name)
    {
        if (_stories.TryGetValue(name, out var known)) return known;

        var part = DocxParts.Named(root, name);

        var story = part?.Children.FirstOrDefault(child => child.Node is DocxElement { Ignored: false, Space: DocxSpaces.W, Local: "hdr" or "ftr" });
        var dynamic = story is not null && story.Node.SelfAndDescendants().Any(node => node is DocxRun { Field.Field.Dynamic: true });
        var framed = story is not null && story.Children.Any(child => child.Node is DocxParagraph { Look.Frame: { DropCap: null or "none" } });

        return _stories[name] = (story, dynamic, framed);
    }

    /// <summary>
    /// <paramref name="story"/>, a header — or, where not <paramref name="header"/>, a footer — laid <paramref name="width"/> wide for <paramref name="page"/>:
    /// its blocks one under another, and its paragraphs set in frames placed where they say on the page, apart from the rest — one set in line with the
    /// text taking its height among them — what each keeps text off kept with the tree (<see cref="DocxFraming.KeepOffsOf"/>), for the page's body to be
    /// set round.
    /// </summary>
    private (LayoutTree, double)? Lay(ContentPart story, string name, double width, DocxPlace place, DocxPage page, bool header)
    {
        var build = new LayoutBuilder(laying.Medium);
        build.Open(DocxPieceKinds.Header, story, stops: LayoutStops.None);

        var section = page.Section;
        var left = DocxUnits.Dip(section.Start + section.Gutter);
        var y = 0.0;
        DocxParagraph? above = null;

        // Each frame and where the story had come to at it; one set in line is laid as it is come to — measured from the story's top, since only once
        // the story's height is known is where it stands on the page — the rest once it is.
        var frames = new List<(List<ContentPart> Run, DocxFrame Frame, double FlowY, DocxFramed? InLine)>();
        var blocks = story.Children.Where(child => child.Node is DocxElement { Ignored: false } and not { Role: Roles.Open or Roles.Close }).ToList();
        for (var at = 0; at < blocks.Count; at++)
        {
            var block = blocks[at];

            // Paragraphs one after another framed alike stand in one frame, apart from the story's text.
            if (block.Node is DocxParagraph { Look.Frame: { DropCap: null or "none" } frame })
            {
                var run = new List<ContentPart> { block };
                while (at + 1 < blocks.Count && blocks[at + 1].Node is DocxParagraph { Look.Frame: { } next } && Equals(next, frame)) run.Add(blocks[++at]);

                var inLine = frame.YAlign == "inline" ? _framing.Framed(run, frame, page, (left, width), y, name) : null;
                frames.Add((run, frame, y, inLine));
                if (inLine is not null) y += inLine.Box.Height;
                above = null;
                continue;
            }

            if (laying.Lay(block, name, width, place) is not { } laid) continue;

            if (block.Node is DocxParagraph paragraph)
            {
                y += DocxPaging.Before(paragraph, above, first: above is null);
                build.Mount(new LayoutMount(laid.Tree), new LayoutPoint(0, y));
                y += laid.Height + DocxPaging.After(paragraph, at + 1 < blocks.Count ? blocks[at + 1].Node as DocxParagraph : null);
                above = paragraph;
                continue;
            }

            build.Mount(new LayoutMount(laid.Tree), new LayoutPoint(0, y));
            y += laid.Height;
            above = null;
        }

        // Where the story stands on the page, as the page puts it down: a header its distance from the top, a footer its height above its distance from the foot.
        var top = header ? DocxUnits.Dip(section.Header) : page.Height - DocxUnits.Dip(section.Footer) - y;
        var keptOff = new List<DocxKeepOff>();
        foreach (var (run, frame, flowY, inLine) in frames)
        {
            // One set in line stands where the story put it, measured from the story's top; the rest where they say on the page.
            var framed = inLine ?? _framing.Framed(run, frame, page, (left, width), top + flowY, name);
            var by = new LayoutPoint(-left, inLine is null ? -top : 0);
            if (framed is null)
            {
                // A frame that cannot be set is set where it stands among the story's text, over what follows it.
                var down = flowY;
                foreach (var part in run)
                {
                    if (laying.Lay(part, name, width, place) is not { } laid) continue;
                    build.Mount(new LayoutMount(laid.Tree), new LayoutPoint(0, down));
                    down += laid.Height;
                }

                continue;
            }

            if (_framing.Decorated(framed)) _framing.Decorate(build, framed, by);
            foreach (var (line, _, at) in framed.Lines) build.Mount(line, new LayoutPoint(at.X + by.X, at.Y + by.Y));
            if (framed.KeepOff is { } keepOff) keptOff.Add(inLine is null ? keepOff : keepOff with { Box = LayoutRect.Offset(keepOff.Box, 0, top) });
        }

        build.Covers(new LayoutRect(0, 0, width, Math.Max(y, 1)));
        build.Close();
        var tree = build.Seal();
        if (keptOff.Count > 0) DocxFraming.KeepOffs.AddOrUpdate(tree, keptOff);
        return (tree, y);
    }
}
