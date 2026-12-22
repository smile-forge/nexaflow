using System.Globalization;
using System.Runtime.InteropServices;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Layout.Docx;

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

        // Each block and each frame with where the story had come to at it, put down once the story's height — and so where it stands on the page — is
        // known. A frame set in line is laid as it is come to as well, for the room it takes.
        var stood = new List<(ContentPart Block, LayoutTree Tree, double Down, DocxParagraphPlace? Place)>();
        var frames = new List<(List<ContentPart> Run, DocxFrame Frame, double FlowY)>();
        var blocks = story.Children.Where(child => child.Node is DocxElement { Ignored: false } and not { Role: Roles.Open or Roles.Close }).ToList();
        for (var at = 0; at < blocks.Count; at++)
        {
            var block = blocks[at];

            // Paragraphs one after another framed alike stand in one frame, apart from the story's text.
            if (block.Node is DocxParagraph { Look.Frame: { DropCap: null or "none" } frame })
            {
                var run = new List<ContentPart> { block };
                while (at + 1 < blocks.Count && blocks[at + 1].Node is DocxParagraph { Look.Frame: { } next } && Equals(next, frame)) run.Add(blocks[++at]);

                frames.Add((run, frame, y));
                if (frame.YAlign == "inline" && _framing.Framed(run, frame, page, (left, width), y, name) is { } inLine) y += inLine.Box.Height;
                above = null;
                continue;
            }

            if (laying.Lay(block, name, width, place) is not { } laid) continue;

            if (block.Node is DocxParagraph paragraph)
            {
                var before = DocxPaging.Before(paragraph, above, first: above is null, facts.Settings);
                var after = DocxPaging.After(paragraph, at + 1 < blocks.Count ? blocks[at + 1].Node as DocxParagraph : null);
                stood.Add((block, laid.Tree, y + before, new DocxParagraphPlace(y, before, after)));
                y += before + laid.Height + after;
                above = paragraph;
                continue;
            }

            stood.Add((block, laid.Tree, y, null));
            y += laid.Height;
            above = null;
        }

        // Where the story stands on the page, as the page puts it down: a header its distance from the top, a footer its height above its distance from the foot.
        var top = header ? DocxUnits.Dip(section.Header) : page.Height - DocxUnits.Dip(section.Footer) - y;
        foreach (var (part, laid, down, within) in stood)
            build.Mount(new LayoutMount(within is { } put ? laying.Stood(part, laid, put with { Top = top + put.Top }) : laying.Stood(laid, new LayoutPoint(left, top + down))), new LayoutPoint(0, down));

        var keptOff = new List<DocxKeepOff>();
        var by = new LayoutPoint(-left, -top);
        foreach (var (run, frame, flowY) in frames)
        {
            var framed = _framing.Framed(run, frame, page, (left, width), top + flowY, name);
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
            if (framed.KeepOff is { } keepOff) keptOff.Add(keepOff);
        }

        build.Covers(new LayoutRect(0, 0, width, Math.Max(y, 1)));
        build.Close();
        var tree = build.Seal();
        if (keptOff.Count > 0) DocxFraming.KeepOffs.AddOrUpdate(tree, keptOff);
        return (tree, y);
    }
}
