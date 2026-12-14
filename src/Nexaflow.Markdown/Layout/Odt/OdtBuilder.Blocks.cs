using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Markdown.Odt;
using Nexaflow.Markdown.Odt.Stages;

using static Nexaflow.Markdown.Odt.Stages.OdtNames;

namespace Nexaflow.Markdown.Layout.Odt;

public sealed partial class OdtBuilder
{
    /// <summary>The document's endnotes, gathered as their citations are laid, set after the end of its text.</summary>
    private readonly List<OdtSlice> _endnotes = [];

    /// <summary>The blocks <paramref name="holder"/> holds, laid at <paramref name="width"/>, in order.</summary>
    private List<OdtSlice> Blocks(ContentPart holder, double width)
    {
        var slices = new List<OdtSlice>();
        foreach (var part in Elements(holder)) slices.AddRange(Block(part, width));

        return slices;
    }

    /// <summary>
    /// <paramref name="part"/> laid <paramref name="width"/> wide as the slices the pages are filled with — a block of the text kept from one laying to
    /// the next (<see cref="Memory"/>), by the very block it is: laid again only where it is no longer the block it was, or what laying it turns on
    /// has changed, and else handed to the pages again as the slices it was laid as, standing where it now stands, with the endnotes it holds. A kept
    /// slice whose tree no laying made has let go of its measuring, and is laid again from the block as it now reads where a page asks for it.
    /// A block that shows the page it lands on, or that could not be laid without trouble, is laid every time.
    /// </summary>
    private List<OdtSlice> Block(ContentPart part, double width)
    {
        if (!part.Node.IsOrigin || Memory is null) return Afresh(part, width);

        if (RecalledBlock(part, width, _noteWidth) is { } kept)
        {
            var move = new OdtMove(kept.Part, part);
            _endnotes.AddRange(kept.Endnotes.ConvertAll(note => note.MovedTo(move)));
            return kept.Slices.ConvertAll(slice => slice.MovedTo(move));
        }

        var (trouble, endnotes, paged) = (_trouble.Count, _endnotes.Count, _paged);
        var slices = Afresh(part, width);
        if (_trouble.Count != trouble || _paged != paged) return slices;

        var basis = LayingAt(width, _noteWidth);
        var laid = new LaidBlock(part, slices, _endnotes.GetRange(endnotes, _endnotes.Count - endnotes));
        laid.Kept();
        OdtKept.Keep(Memory, typeof(OdtBuilder), part.Node, basis, laid);
        _touched.Add(laid);

        // The pages are handed copies, so what they make of a slice — its breaks taken, its parting — is never made of the one kept.
        _endnotes.RemoveRange(endnotes, _endnotes.Count - endnotes);
        _endnotes.AddRange(laid.Endnotes.ConvertAll(note => note.MovedTo(null)));
        return slices.ConvertAll(slice => slice.MovedTo(null));
    }

    /// <summary>
    /// What <paramref name="part"/> was laid as <paramref name="width"/> wide, its notes <paramref name="noteWidth"/>, where that is kept — every slice
    /// of it that let go of its measuring laid again from <paramref name="part"/>, the block as this reading has it, where a page asks for it — or null
    /// where nothing is kept for it.
    /// </summary>
    private LaidBlock? RecalledBlock(ContentPart part, double width, double noteWidth)
    {
        if (OdtKept.Recalled<LaidBlock>(Memory, typeof(OdtBuilder), part.Node, LayingAt(width, noteWidth)) is not { } kept) return null;

        // Only a slice that let go of its measuring, or carries slices of its own, is ever laid again from the block as it now reads.
        if (kept.Rearms)
        {
            var again = new Lazy<(List<OdtSlice> Slices, List<OdtSlice> Endnotes)>(() => Relaid(part, width, noteWidth));
            kept.LaidAgainBy(() => again.Value, part);
        }

        _touched.Add(kept);
        return kept;
    }

    /// <summary>
    /// What laying a block of the text turns on besides the block, laid <paramref name="width"/> wide with its notes <paramref name="noteWidth"/> — said
    /// once for each room a laying lays its blocks in, which is mostly one.
    /// </summary>
    private Laying LayingAt(double width, double noteWidth) =>
        _laying is { } last && last.Width == width && last.NoteWidth == noteWidth
            ? last
            : _laying = new Laying(width, noteWidth, K, IsReadOnly, Document.Sheet, Document.Settings, Pictures, Changes, Style, Medium);

    private Laying? _laying;

    /// <summary>
    /// <paramref name="part"/> laid afresh, its notes <paramref name="noteWidth"/> wide, for the slices of a kept laying that let go of their measuring:
    /// the same slices, since the block reads as it did — and what laying it says to the document, its endnotes and its trouble, taken back, since the
    /// kept laying said it already.
    /// </summary>
    private (List<OdtSlice> Slices, List<OdtSlice> Endnotes) Relaid(ContentPart part, double width, double noteWidth)
    {
        var (trouble, endnotes, paged, notes) = (_trouble.Count, _endnotes.Count, _paged, _noteWidth);
        _noteWidth = noteWidth;

        var slices = Afresh(part, width);
        var held = _endnotes.GetRange(endnotes, _endnotes.Count - endnotes);

        _endnotes.RemoveRange(endnotes, held.Count);
        _trouble.RemoveRange(trouble, _trouble.Count - trouble);
        (_paged, _noteWidth) = (paged, notes);

        return (slices, held);
    }

    /// <summary>The blocks kept from one laying to the next that this laying laid or handed to its pages: each lets go of what it did not lay once the pages are put down.</summary>
    private readonly List<LaidBlock> _touched = [];

    /// <summary>What a block of the text was laid as: the block as it read then, its slices, and the endnotes it holds.</summary>
    private sealed record LaidBlock(ContentPart Part, List<OdtSlice> Slices, List<OdtSlice> Endnotes)
    {
        /// <summary>Says every slice of it is laid from <see cref="Part"/>.</summary>
        public void Kept()
        {
            foreach (var slice in Slices) slice.Kept(Part);
            foreach (var note in Endnotes) note.Kept(Part);
        }

        /// <summary>Lets every slice of it whose tree was not laid go of its measuring (<see cref="OdtSlice.LetGo"/>).</summary>
        public void LetGo()
        {
            foreach (var slice in Slices) slice.LetGo();
            foreach (var note in Endnotes) note.LetGo();
        }

        /// <summary>Whether any slice of it could be laid again (<see cref="OdtSlice.Rearms"/>).</summary>
        public bool Rearms
        {
            get
            {
                foreach (var slice in Slices) if (slice.Rearms) return true;
                foreach (var note in Endnotes) if (note.Rearms) return true;

                return false;
            }
        }

        /// <summary>Lays every slice of it that let go of its measuring as the same slice of <paramref name="again"/>, the block laid again from <paramref name="now"/>.</summary>
        public void LaidAgainBy(Func<(List<OdtSlice> Slices, List<OdtSlice> Endnotes)> again, ContentPart now)
        {
            for (var at = 0; at < Slices.Count; at++)
            {
                if (!Slices[at].Rearms) continue;

                var slice = at;
                Slices[slice].LaidAgainBy(() => again().Slices[slice], now);
            }

            for (var at = 0; at < Endnotes.Count; at++)
            {
                if (!Endnotes[at].Rearms) continue;

                var note = at;
                Endnotes[note].LaidAgainBy(() => again().Endnotes[note], now);
            }
        }
    }

    /// <summary>
    /// What laying a block of the text turns on besides the block: the room it is laid in and the room its footnotes are, how big a point is laid,
    /// whether it is only read, the sheet, what the document's settings say, the pictures it finds, the changes it tracks, the style and the medium.
    /// </summary>
    private sealed record Laying(double Width, double NoteWidth, double K, bool ReadOnly, OdtStyleSheet Sheet, OdtSettings Settings,
                                 OdtKeptEntries<LayoutPicture> Pictures, OdtKeptEntries<OdtChange> Changes, LayoutStyle Style, ILayoutMedium Medium);

    /// <summary>The pictures the document finds, compared by what they are.</summary>
    private OdtKeptEntries<LayoutPicture> Pictures => _pictures ??= new(Document.Pictures);

    private OdtKeptEntries<LayoutPicture>? _pictures;

    /// <summary>The changes the document tracks, compared by what they are.</summary>
    private OdtKeptEntries<OdtChange> Changes => _changes ??= new(Document.Changes);

    private OdtKeptEntries<OdtChange>? _changes;

    /// <summary>How many runs showing the page they land on have been gathered: a block laid showing one is never kept.</summary>
    private int _paged;

    /// <summary>One block laid at <paramref name="width"/>: a paragraph's lines, a table's rows, a list's paragraphs, a section, an index.</summary>
    private List<OdtSlice> Afresh(ContentPart part, double width)
    {
        var element = Element(part);
        var name = element.Name;

        if (name == Text.P || name == Text.H) return Paragraph(part, width);
        if (name == Table.TableElement) return Tabled(part, width);
        if (name == Text.Section) return Sectioned(part, width);

        if (name == Text.List || name == Text.ListItem || name == Text.ListHeader || name == Text.NumberedParagraph
            || name == Text.IndexBody || name == Text.IndexTitle || name.Local.EndsWith("index", StringComparison.Ordinal)
            || name == Text.TableOfContent || name.Local == "bibliography" || name == Text.NoteBody)
        {
            // What holds blocks: its blocks, in order — an index's title and body, its source's settings drawing nothing.
            var held = new List<OdtSlice>();
            foreach (var child in Elements(part))
                if (!Element(child).Name.Local.EndsWith("-source", StringComparison.Ordinal)) held.AddRange(Block(child, width));

            return held;
        }

        // A frame anchored to the page, standing in the text between its blocks: placed on the page that text lands on.
        if (OdtNames.Shaped(name)) return Unanchored(part, element, width);

        // What draws nothing in the flow: the changes the document tracks, its declarations, its forms, a page break written as one.
        if (name == Text.TrackedChanges || name == Text.SequenceDecls || name == Text.VariableDecls || name == Text.UserFieldDecls
            || name == Office.Forms || name == Text.SoftPageBreak || name.Local.EndsWith("-decls", StringComparison.Ordinal))
            return [];

        // Anything else holding blocks — a change's own paragraphs, a container nothing names — lays what it holds.
        return Blocks(part, width);
    }

    /// <summary>
    /// What a block says breaks before it — the master page its first paragraph or table names, the number that page starts at, a page or
    /// column break — taken before it is laid, so it is laid at the width of where it lands.
    /// </summary>
    private (string? Master, int? Number, OdtBreak Broken) Leading(ContentPart block)
    {
        var first = Firsts(block).FirstOrDefault();
        if (first is null) return (null, null, OdtBreak.None);

        return Element(first).Worked switch
        {
            OdtParagraphLook paragraph => (paragraph.MasterPage, paragraph.PageNumber, paragraph.BreakBefore),
            OdtTableLook table => (table.MasterPage, null, table.BreakBefore),
            _ => (null, null, OdtBreak.None),
        };

        static IEnumerable<ContentPart> Firsts(ContentPart part)
        {
            var element = Element(part);
            if (element.Is(Text.P) || element.Is(Text.H) || element.Is(Table.TableElement)) { yield return part; yield break; }
            if (OdtNames.Shaped(element.Name) || element.Is(Text.Note) || element.Is(Office.Annotation)) yield break;

            foreach (var child in Elements(part))
                foreach (var found in Firsts(child))
                {
                    yield return found;
                    yield break;
                }
        }
    }

    // ── Sections ────────────────────────────────────────────────────────────

    /// <summary>
    /// A section: nothing where it is hidden; its blocks in from its margins; and, set in columns, one block of its own whose slices the
    /// pages share among its columns.
    /// </summary>
    private List<OdtSlice> Sectioned(ContentPart part, double width)
    {
        var look = Element(part).Worked as OdtSectionLook ?? OdtSectionLook.Unsaid;
        if (look.Hidden) return [];

        var k = K;
        var left = look.Box.MarginLeft * k;
        var room = Math.Max(width - left - (look.Box.MarginRight * k), k * 36);

        if (look.Columns.Count < 2)
        {
            var slices = Blocks(part, room);
            foreach (var slice in slices) slice.X += left;

            return slices;
        }

        var areas = Columned(look.Columns, 0, room);
        var inner = Blocks(part, areas.Min(area => area.Width));

        var holder = Breaking(OdtBreak.None);
        return
        [
            new OdtSlice(holder.Tree, 0)
            {
                X = left,
                Columns = new OdtColumnBlock(look.Columns, room, look.Balanced, inner),
            },
        ];
    }

    /// <summary>A frame anchored to the page, standing between blocks: a slice of no height carrying it to the page.</summary>
    private List<OdtSlice> Unanchored(ContentPart part, OdtElementNode element, double width)
    {
        var runs = new List<Run>();
        var anchored = new List<Anchored>();
        Framed(part, element, new OdtRunLook(), runs, anchored, width);

        var holder = Breaking(OdtBreak.None);
        var floats = anchored.Select(each => each.Drift).Concat(runs.SelectMany(run => run.Floats ?? [])).ToList();

        return floats.Count == 0 ? [] : [new OdtSlice(holder.Tree, 0) { Floats = floats }];
    }

    // ── Notes ───────────────────────────────────────────────────────────────

    /// <summary>
    /// A note: its citation in the line, set as the document sets its citations; its body laid with the citation leading it — at the foot of
    /// the page the citation lands on, for a footnote, or after the end of the text, for an endnote.
    /// </summary>
    private void Noted(ContentPart part, OdtElementNode element, OdtRunLook around, List<Run> runs)
    {
        var look = element.Worked as OdtNoteLook ?? new OdtNoteLook(around with { Raise = 0.33, Scale = 0.58 }, around, Endnote: false);
        var citation = Child(part, Text.NoteCitation);
        var written = citation is null ? string.Empty : Element(citation)[Text.Name] is { Length: > 0 } label ? label : OdtWords.Characters(Element(citation));

        // A citation written empty is cited by the note's number, as LibreOffice numbers its notes.
        var said = written.Trim().Length > 0 ? written : look.Number;

        var body = Child(part, Text.NoteBody);
        var lead = new Run(RunKind.Words, said, citation ?? part, look.InBody, Maps: false);

        var width = Math.Max(_noteWidth, K * 72);
        var slices = new List<OdtSlice>();

        if (body is not null)
        {
            var first = true;
            foreach (var block in Elements(body))
            {
                if (first && (Is(block, Text.P) || Is(block, Text.H)))
                {
                    slices.AddRange(Paragraph(block, width, lead));
                    first = false;
                }
                else slices.AddRange(Block(block, width));
            }
        }

        if (look.Endnote) _endnotes.AddRange(slices);

        runs.Add(new Run(RunKind.Words, said, citation ?? part, look.Citation, Maps: false) { Notes = look.Endnote ? null : slices });
    }

    /// <summary>How wide a page's footnotes are laid: the width of the room the text is being laid in.</summary>
    private double _noteWidth;

    // ── Comments ────────────────────────────────────────────────────────────

    /// <summary>The paper a comment is written on, beside the page.</summary>
    private const uint CommentPaper = 0xFFFFF4C4;

    private const uint CommentEdge = 0xFFE0C040;

    /// <summary>How wide a comment beside the page is, in points.</summary>
    private const double CommentWidth = 150;

    /// <summary>
    /// A comment: a mark where it stands in the line, and beside the page, level with its line, its words on paper of their own under who
    /// wrote it and when.
    /// </summary>
    private void Commented(ContentPart part, OdtElementNode element, OdtRunLook around, List<Run> runs)
    {
        var k = K;
        var width = CommentWidth * k;
        var pad = 4 * k;

        var who = element.Element(Dc.Creator) is { } creator ? OdtWords.Characters(creator) : null;
        var when = element.Element(Dc.Date) is { } date ? OdtWords.Characters(date) : null;
        var heading = string.Join(", ", new[] { who, when?.Replace('T', ' ') }.Where(said => !string.IsNullOrEmpty(said)));

        var slices = new List<OdtSlice>();
        foreach (var block in Elements(part))
            if (Is(block, Text.P) || Is(block, Text.H) || Is(block, Text.List)) slices.AddRange(Block(block, width - (2 * pad)));

        var into = new LayoutBuilder(Medium);
        into.Open(OdtPieceKinds.Comment, part, stops: LayoutStops.None);

        var y = pad;
        if (heading.Length > 0)
        {
            var said = Medium.Shape(heading, Face(around with { Size = 8, Weight = 700, Italic = false }), 8 * k, Ink(0xFF555555));
            said.Bound(width - (2 * pad), LayoutAlign.Left);
            into.Draw(new TextMark(said, new LayoutPoint(pad, y), Ink(0xFF555555)));
            y += said.Height + (pad / 2);
        }

        var body = new LayoutBuilder(Medium);
        body.Open(OdtPieceKinds.Box, stops: LayoutStops.None);
        var down = 0.0;
        foreach (var slice in slices)
        {
            down += slice.Before;
            body.Graft(slice.Tree, new LayoutPoint(slice.X, down));
            down += slice.Height + slice.After;
        }

        body.Close();

        var height = y + down + pad;
        into.Draw(new WashMark(new LayoutRect(0, 0, width, height), Ink(CommentPaper)));
        into.Draw(new GeometryMark(Medium.Rectangle(new LayoutRect(0, 0, width, height)), null, Medium.Stroke(Ink(CommentEdge), 1)));
        into.Graft(body.Seal(), new LayoutPoint(pad, y));
        into.Close();

        var mark = new LayoutBuilder(Medium);
        mark.Open(OdtPieceKinds.Comment, part, stops: LayoutStops.None);
        mark.Draw(new RuleMark(new LayoutRect(0, 0, Math.Max(k, 1), Size(around)), Ink(CommentEdge)));
        mark.Close();

        runs.Add(new Run(RunKind.Inset, string.Empty, part, around, Maps: false)
        {
            Inset = mark.Seal(),
            InsetWidth = 0,
            InsetHeight = Size(around),
            InsetBaseline = Size(around) * 0.8,
            Floats = [new OdtFloat(into.Seal(), 0, 0, width, height, OnPage: false, Behind: false, Page: null) { Margin = true }],
        });
    }

    // ── Ruby ────────────────────────────────────────────────────────────────

    /// <summary>A ruby: its base set in the line with its reading set small and centred above it.</summary>
    private void Rubied(ContentPart part, OdtElementNode element, OdtRunLook look, List<Run> runs)
    {
        var basePart = Child(part, Text.RubyBase);
        var textPart = Child(part, Text.RubyText);
        var said = basePart is null ? string.Empty : OdtWords.Of(Element(basePart));
        var reading = textPart is null ? string.Empty : OdtWords.Characters(Element(textPart));

        var face = Face(look);
        var size = Size(look);
        var ink = Inked(look, look.Wash);
        var under = Medium.Shape(said.Length == 0 ? " " : said, face, size, ink);
        var over = Medium.Shape(reading.Length == 0 ? " " : reading, face, size * 0.5, ink);
        var width = Math.Max(under.WidthWithSpace, over.WidthWithSpace);

        var into = new LayoutBuilder(Medium);
        into.Open(OdtPieceKinds.Box, part, stops: LayoutStops.None);
        LayoutText.Words(into, over, new LayoutPoint((width - over.Width) / 2, 0), double.PositiveInfinity, LayoutAlign.Left,
                         textPart ?? (ISourcePart)part, OdtPieceKinds.Words, maps: false, writes: true, ink: ink);
        LayoutText.Words(into, under, new LayoutPoint((width - under.Width) / 2, over.Height), double.PositiveInfinity, LayoutAlign.Left,
                         basePart ?? (ISourcePart)part, OdtPieceKinds.Words, maps: false, writes: true, ink: ink);
        into.Close();

        runs.Add(new Run(RunKind.Inset, string.Empty, part, look, Maps: false)
        {
            Inset = into.Seal(),
            InsetWidth = width,
            InsetHeight = over.Height + under.Height,
            InsetBaseline = over.Height + under.Baseline,
        });
    }
}
