using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout.Prose;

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
    public const double Margin = 8;

    private static readonly LayoutColor Paper = LayoutColor.Of(255, 255, 255);

    protected override Laid? Build()
    {
        if (Reading.Root.Node is not DocxDocument document) return null;

        var root = Reading.Root;
        var facts = document.Facts;
        var types = new DocxTypesetting(Medium, facts);
        var objects = new DocxObjects(types, this);
        var laying = new DocxBlockLaying(types, objects);

        var head = -1;
        var tail = -1;
        for (var at = 0; at < root.Children.Count; at++)
        {
            if (root.Children[at].Node is DocxBodyHead) head = at;
            else if (root.Children[at].Node is DocxBodyTail) tail = at;
        }

        if (head < 0 || tail < head) return AsSource(Style.Says("Docx.Content.NoBody"));

        var main = ((DocxBodyHead)root.Children[head].Node).Story;
        var sections = Sections(root, head, tail, ((DocxBodyTail)root.Children[tail].Node).Section, main, laying);

        var headers = new DocxMargins(root, facts, laying, main);
        var paging = new DocxPaging(types, laying, (page, header) => headers.Laid(page, header, sections));
        var pages = paging.Pages(sections);

        var paper = Background(root.Children[head].Node as DocxBodyHead, facts, types);
        return Composed(pages, paper);
    }

    /// <summary>Unreadable source shown in a monospaced face, so it reads as the markup it is.</summary>
    protected override LayoutCharacters Characters => new(Style.Face("Cascadia Code, Consolas, monospace"), 13, Style.Text);

    /// <summary>A page is drawn at its own size, whatever room it lands in.</summary>
    protected override double Within(double room) => double.PositiveInfinity;

    /// <summary>The body's blocks, each laid at its section's column's width, gathered into the sections they end.</summary>
    private List<DocxFlowSection> Sections(ContentPart root, int head, int tail, DocxSection last, string main, DocxBlockLaying laying)
    {
        // Which section each block is in is said by the paragraph ending it, so the sections are found before anything is laid.
        var ends = new List<(int Upto, DocxSection Section)>();
        for (var at = head + 1; at < tail; at++)
            if (root.Children[at].Node is DocxParagraph { Section: { } ending }) ends.Add((at, ending));
        ends.Add((tail - 1, last));

        var kept = LaidBlocks.Of(root);
        var sections = new List<DocxFlowSection>(ends.Count);
        var from = head + 1;

        foreach (var (upto, section) in ends)
        {
            var width = section.ColumnPlaces().Select(column => DocxUnits.Dip(column.Width)).DefaultIfEmpty(DocxUnits.Dip(section.TextWidth)).First();
            var blocks = new List<DocxFlowBlock>();

            for (var at = from; at <= upto; at++)
            {
                var part = root.Children[at];
                if (part.Derived || part.Role == Roles.Trivia || part.Node is not DocxElement) continue;

                if (Kept(kept?.For(at), part, width) is { } again) blocks.Add(again);
                else if (laying.Lay(part, main, width) is { } laid)
                {
                    blocks.Add(new DocxFlowBlock(part, laid.Tree, laid.Height));
                    if (kept?.For(at) is { } slot) slot.Last = new KeptLaying(part, laid.Tree, laid.Height, width, [], width, IsReadOnly);
                }
            }

            sections.Add(new DocxFlowSection(section, blocks));
            from = upto + 1;
        }

        return sections;
    }

    /// <summary>A block as it was laid last time, where it reads as it did and is laid at the same width — every piece standing for what it now stands for.</summary>
    private DocxFlowBlock? Kept(LaidBlock? slot, ContentPart part, double width)
    {
        if (slot?.Last is not { } last || last.Room != width || last.IsReadOnly != IsReadOnly || last.At(part) is not { } moved) return null;

        var tree = last.Tree.Parted(moved.Parts, moved.Mounts);
        slot.Last = last with { Part = part, Tree = tree };
        return new DocxFlowBlock(part, tree, last.Height);
    }

    /// <summary>The colour of the paper: white, or the document's background where its settings say to draw it.</summary>
    private static LayoutInk Background(DocxBodyHead? head, DocxFacts facts, DocxTypesetting types)
    {
        if (facts.Settings.DisplayBackground && head?.Background is { } background && facts.Theme.Resolved(DocxColor.Of(background, "color")) is { } rgb)
            return types.Ink(rgb);

        return types.Ink(0xFF000000 | ((uint)Paper.R << 16) | ((uint)Paper.G << 8) | Paper.B);
    }

    /// <summary>Every page one under another, each at its own size on its paper, with room round it.</summary>
    private Laid Composed(IReadOnlyList<DocxPage> pages, LayoutInk paper)
    {
        var build = new LayoutBuilder(Medium, pages.Count * 8);
        build.Open(DocxPieceKinds.Pages, stops: LayoutStops.None);

        var (wide, tall) = (0.0, 0.0);
        foreach (var page in pages)
        {
            var sheet = new LayoutRect(0, 0, page.Width, page.Height);
            build.Open(DocxPieceKinds.Page, null, new LayoutPoint(Margin, tall + Margin), LayoutStops.None, paints: new LayoutPaint(Clip: Medium.Rectangle(sheet)));
            build.PageOn(sheet);
            build.Draw(new WashMark(sheet, paper));

            if (page.Behind.Count > 0)
            {
                build.Open(DocxPieceKinds.Decoration, stops: LayoutStops.None);
                foreach (var draw in page.Behind) draw(build);
                build.Close();
            }

            if (page.Header is { } header) build.Mount(new LayoutMount(header.Tree), header.At);
            foreach (var (mount, at) in page.Body) build.Mount(mount, at);
            if (page.Footer is { } footer) build.Mount(new LayoutMount(footer.Tree), footer.At);

            build.Covers(sheet);
            build.Close();

            wide = Math.Max(wide, page.Width + (2 * Margin));
            tall += page.Height + (2 * Margin);
        }

        build.Close();
        return new Laid(build.Seal(), wide, tall, []);
    }
}

/// <summary>
/// The headers and footers of a document's pages: which of a section's a page takes — its first page's, an even page's, or its usual one —
/// each a section does not name taken from the section before it, as Word takes them; each laid at the width of its section's text.
/// </summary>
internal sealed class DocxMargins(ContentPart root, DocxFacts facts, DocxBlockLaying laying, string main)
{
    private readonly Dictionary<(string Part, double Width), (LayoutTree, double)?> _laid = [];

    public (LayoutTree Tree, double Height)? Laid(DocxPage page, bool header, IReadOnlyList<DocxFlowSection> sections)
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

        var width = DocxUnits.Dip(page.Section.TextWidth);
        if (_laid.TryGetValue((relationship.Target, width), out var known)) return known;

        return _laid[(relationship.Target, width)] = Lay(relationship.Target, width);
    }

    private (LayoutTree, double)? Lay(string name, double width)
    {
        ContentPart? part = null;
        foreach (var child in root.Children)
            if (DocxParts.NameOf(child.Node) is { } named && string.Equals(named, name, StringComparison.OrdinalIgnoreCase))
            {
                part = child;
                break;
            }

        var story = part?.Children.FirstOrDefault(child => child.Node is DocxElement { Ignored: false, Space: DocxSpaces.W, Local: "hdr" or "ftr" });
        if (story is null) return null;

        var build = new LayoutBuilder(laying.Medium);
        build.Open(DocxPieceKinds.Header, story, stops: LayoutStops.None);

        var y = 0.0;
        DocxParagraph? above = null;
        var blocks = story.Children.Where(child => child.Node is DocxElement { Ignored: false } and not { Role: Roles.Open or Roles.Close }).ToList();
        for (var at = 0; at < blocks.Count; at++)
        {
            var block = blocks[at];
            if (laying.Lay(block, name, width) is not { } laid) continue;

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

        build.Covers(new LayoutRect(0, 0, width, Math.Max(y, 1)));
        build.Close();
        return (build.Seal(), y);
    }
}
