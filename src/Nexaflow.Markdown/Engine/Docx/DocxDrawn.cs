using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;

namespace Nexaflow.Markdown.Engine.Docx;

/// <summary>What a stretch of a document's markup is to a reader writing in it.</summary>
internal enum DocxPieceKind
{
    /// <summary>Characters drawn as they are written — words in a <c>w:t</c>.</summary>
    Letters,

    /// <summary>One character drawn for something written as more — <c>&amp;amp;</c>, a CDATA section's character.</summary>
    Letter,

    /// <summary>A tab, a break or a hyphen written as an element: taken back whole.</summary>
    Mark,

    /// <summary>Something drawn that is no words — a drawing, a symbol, a note's mark, a field showing what it works out: taken back whole.</summary>
    Object,

    /// <summary>The end of a paragraph another follows: taking it back joins the two.</summary>
    End,

    /// <summary>What a change may not cross: the end of a cell, of a row, of a story, a paragraph's end against a table.</summary>
    Stop,
}

/// <summary>
/// One stretch of what a document draws, as a reader writing in it meets it: what it is, the stretch of markup it stands for, the part it is
/// drawn from, what it reads as, and the run and paragraph it stands in.
/// </summary>
internal readonly record struct DocxPiece(DocxPieceKind Kind, int Start, int End, ContentPart Part, string Reads, ContentPart? Run, ContentPart Paragraph);

/// <summary>
/// What a document draws, piece by piece in the order written — its words, its tabs and breaks, its drawings and the ends of its
/// paragraphs — read from the worked-over tree for an edit, so a key takes back what a reader sees and never the markup round it.
/// </summary>
internal static class DocxDrawn
{
    /// <summary>Every piece of <paramref name="root"/> reaching into <paramref name="from"/>…<paramref name="to"/>, in order.</summary>
    public static IEnumerable<DocxPiece> Within(ContentPart root, int from, int to)
    {
        foreach (var paragraph in Paragraphs(root, from, to))
            foreach (var piece in Pieces(paragraph))
                if (piece.End >= from && piece.Start <= to) yield return piece;
    }

    /// <summary>The innermost paragraph holding <paramref name="caret"/> — a text box's, where the caret is in one — or null.</summary>
    public static ContentPart? Holding(ContentPart root, int caret)
    {
        ContentPart? innermost = null;
        foreach (var paragraph in Paragraphs(root, caret, caret))
            if (paragraph.Start <= caret && caret <= paragraph.End) innermost = paragraph;

        return innermost;
    }

    /// <summary>
    /// The piece just before <paramref name="caret"/> — what Backspace takes back: in the paragraph holding it, or at that paragraph's start
    /// the end of the paragraph before it — or null where there is none.
    /// </summary>
    public static DocxPiece? Before(ContentPart root, int caret)
    {
        if (Holding(root, caret) is not { } paragraph) return null;

        DocxPiece? last = null;
        foreach (var piece in Pieces(paragraph))
            if (piece.Kind is not (DocxPieceKind.End or DocxPieceKind.Stop) && piece.Start < caret) last = piece;

        if (last is not null) return last;

        return Previous(paragraph) is { } before ? Ending(before) : new DocxPiece(DocxPieceKind.Stop, paragraph.Start, paragraph.Start, paragraph, string.Empty, null, paragraph);
    }

    /// <summary>The piece just after <paramref name="caret"/> — what Delete takes — or null where there is none.</summary>
    public static DocxPiece? After(ContentPart root, int caret)
    {
        if (Holding(root, caret) is not { } paragraph) return null;

        foreach (var piece in Pieces(paragraph))
            if (piece.Kind is DocxPieceKind.End or DocxPieceKind.Stop ? piece.Start >= caret || caret >= Closing(paragraph) : piece.End > caret)
                return piece;

        return null;
    }
    /// <summary>The paragraphs of <paramref name="root"/>, in every story, that reach into <paramref name="from"/>…<paramref name="to"/>.</summary>
    public static IEnumerable<ContentPart> Paragraphs(ContentPart root, int from, int to)
    {
        var waiting = new Stack<ContentPart>();
        waiting.Push(root);

        while (waiting.Count > 0)
        {
            var part = waiting.Pop();
            if (part.Derived || part.End < from || part.Start > to) continue;

            if (part.Node is DocxParagraph)
            {
                yield return part;

                // A paragraph holds others only in what it draws — a text box's story — and those are read where they stand.
                foreach (var inner in Inner(part)) waiting.Push(inner);
                continue;
            }

            // Only the parts reaching the stretch are made and gone down through: a long table's other rows are passed over unmade.
            var (first, last) = part.Reaching(from, to);
            for (var at = last; at >= first; at--) waiting.Push(part.ChildAt(at));
        }
    }

    /// <summary>The stories inside a paragraph's drawings, from the last, so they are read in order off a stack.</summary>
    private static IEnumerable<ContentPart> Inner(ContentPart paragraph)
    {
        var stories = new List<ContentPart>();
        foreach (var part in paragraph.SelfAndDescendants())
            if (part.Node is DocxElement { Space: DocxSpaces.W, Local: "txbxContent", Ignored: false }) stories.Add(part);

        stories.Reverse();
        return stories;
    }

    /// <summary>What <paramref name="paragraph"/> draws, piece by piece, its end last.</summary>
    public static IEnumerable<DocxPiece> Pieces(ContentPart paragraph)
    {
        var pieces = Content(paragraph);
        pieces.Add(Ending(paragraph));
        return pieces;
    }

    /// <summary>What <paramref name="paragraph"/> draws, piece by piece, without its end.</summary>
    private static List<DocxPiece> Content(ContentPart paragraph)
    {
        var pieces = new List<DocxPiece>();
        Gather(paragraph, paragraph, null, pieces);
        return pieces;
    }

    private static void Gather(ContentPart holder, ContentPart paragraph, ContentPart? run, List<DocxPiece> pieces)
    {
        foreach (var child in holder.Children)
        {
            if (child.Derived || child.Node is not DocxElement element || element.Ignored) continue;

            switch (element)
            {
                case DocxParagraph when !ReferenceEquals(child, paragraph):
                    continue;

                case DocxRun { Look.Hidden: true }:
                    continue;

                case DocxRun { Field: { } use } when use.Role != DocxFieldRole.Result:
                    continue;

                case DocxRun { Field: { Field.Dynamic: true, Role: DocxFieldRole.Result } }:
                    pieces.Add(new DocxPiece(DocxPieceKind.Object, child.Start, child.End, child, string.Empty, child, paragraph));
                    continue;

                case DocxRun:
                    Gather(child, paragraph, child, pieces);
                    continue;
            }

            if (element.Space != DocxSpaces.W)
            {
                // A formula or anything else drawn of another vocabulary is taken back whole.
                if (element.Space == DocxSpaces.M) pieces.Add(new DocxPiece(DocxPieceKind.Object, child.Start, child.End, child, string.Empty, run, paragraph));
                continue;
            }

            switch (element.Local)
            {
                case "t":
                    Letters(child, paragraph, run, pieces);
                    break;

                case "tab" or "ptab" when run is not null:
                    pieces.Add(new DocxPiece(DocxPieceKind.Mark, child.Start, child.End, child, "\t", run, paragraph));
                    break;

                case "br" or "cr" when run is not null:
                    pieces.Add(new DocxPiece(DocxPieceKind.Mark, child.Start, child.End, child, "\u2028", run, paragraph));
                    break;

                case "noBreakHyphen" when run is not null:
                    pieces.Add(new DocxPiece(DocxPieceKind.Mark, child.Start, child.End, child, "\u2011", run, paragraph));
                    break;

                case "softHyphen" when run is not null:
                    pieces.Add(new DocxPiece(DocxPieceKind.Mark, child.Start, child.End, child, "\u00AD", run, paragraph));
                    break;

                case "drawing" or "pict" or "object" or "sym" or "footnoteReference" or "endnoteReference" or "commentReference" or "ptab":
                    pieces.Add(new DocxPiece(DocxPieceKind.Object, child.Start, child.End, child, string.Empty, run, paragraph));
                    break;

                case "hyperlink" or "ins" or "moveTo" or "fldSimple" or "smartTag" or "customXml" or "dir" or "bdo" or "sdtContent":
                    Gather(child, paragraph, run, pieces);
                    break;

                case "sdt" when child.Children.FirstOrDefault(part => part.Node is DocxElement { Local: "sdtContent" }) is { } content:
                    Gather(content, paragraph, run, pieces);
                    break;

                // What a tracked change took out is drawn struck through, and is no words to write in.
                case "del" or "moveFrom":
                    pieces.Add(new DocxPiece(DocxPieceKind.Object, child.Start, child.End, child, string.Empty, run, paragraph));
                    break;
            }
        }
    }

    private static void Letters(ContentPart t, ContentPart paragraph, ContentPart? run, List<DocxPiece> pieces)
    {
        foreach (var piece in t.Children)
            switch (piece.Kind)
            {
                case DocxKinds.Text when piece.Length > 0:
                    pieces.Add(new DocxPiece(DocxPieceKind.Letters, piece.Start, piece.End, piece, piece.Node.Text, run, paragraph));
                    break;

                case DocxKinds.Reference when DocxMarkup.Decoded(piece.Node.Text) is { } decoded:
                    pieces.Add(new DocxPiece(DocxPieceKind.Letter, piece.Start, piece.End, piece, decoded, run, paragraph));
                    break;

                case DocxKinds.CData:
                    pieces.Add(new DocxPiece(DocxPieceKind.Letter, piece.Start, piece.End, piece, piece.Node.Text[9..^3], run, paragraph));
                    break;
            }
    }

    /// <summary>
    /// The end of <paramref name="paragraph"/>: where it meets the paragraph after it in the same story, taking it back joins the two — or,
    /// with none after it, a stop.
    /// </summary>
    public static DocxPiece Ending(ContentPart paragraph)
    {
        var close = Closing(paragraph);
        if (Next(paragraph) is { } next)
        {
            // An empty paragraph is taken back whole; so is a next one written as one tag, which has no end tag to close this one in, so
            // joining the two is taking it away. Else its end tag and what opens the next, up to where the next's words start.
            var (start, end) = Empty(paragraph) ? (paragraph.Start, next.Start) : OneTag(next) ? (next.Start, next.End) : (close, ContentStart(next));
            return new DocxPiece(DocxPieceKind.End, start, end, paragraph, "\n", null, paragraph);
        }

        return new DocxPiece(DocxPieceKind.Stop, close, close, paragraph, string.Empty, null, paragraph);
    }

    /// <summary>Where <paramref name="paragraph"/>'s end tag starts — its end, for one closing itself.</summary>
    public static int Closing(ContentPart paragraph)
    {
        var last = paragraph.Children.LastOrDefault(part => !part.Derived);
        return last is { Role: Roles.Close } ? last.Start : paragraph.End - (paragraph.Children.Count(part => !part.Derived) <= 1 ? 2 : 0);
    }

    /// <summary>Where <paramref name="paragraph"/>'s own words may start: after its start tag and its properties.</summary>
    public static int ContentStart(ContentPart paragraph)
    {
        var after = paragraph.Start;
        foreach (var child in paragraph.Children)
        {
            if (child.Derived) continue;
            if (child.Role == Roles.Open || child.Node is DocxElement { Space: DocxSpaces.W, Local: "pPr" }) { after = child.End; continue; }
            if (child.Kind is Kinds.Space) continue;
            break;
        }

        return after;
    }

    /// <summary>Whether <paramref name="paragraph"/> holds nothing drawn.</summary>
    public static bool Empty(ContentPart paragraph) => Content(paragraph).Count == 0;

    /// <summary>Whether <paramref name="paragraph"/> is written as one tag, <c>&lt;w:p/&gt;</c> — with no end tag, so nothing joined to it can close in it.</summary>
    public static bool OneTag(ContentPart paragraph) =>
        paragraph.Children.Count(part => !part.Derived) == 1 && paragraph.Children.First(part => !part.Derived).Kind == DocxKinds.Tag;

    /// <summary>The tag a paragraph written as one opens with, written open — its attributes kept — so what goes in it can go before an end tag.</summary>
    public static string Reopening(ContentPart paragraph) => paragraph.Print().TrimEnd()[..^2].TrimEnd() + ">";

    /// <summary>The paragraph before <paramref name="paragraph"/> in its story, where the block before it is one — null where it is not.</summary>
    public static ContentPart? Previous(ContentPart paragraph)
    {
        if (paragraph.Parent is not { } holder) return null;

        var at = -1;
        for (var index = 0; index < holder.Children.Count; index++)
            if (ReferenceEquals(holder.Children[index], paragraph)) { at = index; break; }

        for (var index = at - 1; index >= 0; index--)
        {
            var before = holder.Children[index];
            if (before.Derived || before.Kind is Kinds.Space) continue;

            return before.Node is DocxParagraph ? before : null;
        }

        return null;
    }

    /// <summary>The paragraph after <paramref name="paragraph"/> in its story, where the next block is one — null where it is not.</summary>
    public static ContentPart? Next(ContentPart paragraph)
    {
        if (paragraph.Parent is not { } holder) return null;

        var at = -1;
        for (var index = 0; index < holder.Children.Count; index++)
            if (ReferenceEquals(holder.Children[index], paragraph)) { at = index; break; }

        for (var index = at + 1; index < holder.Children.Count; index++)
        {
            var next = holder.Children[index];
            if (next.Derived || next.Kind is Kinds.Space) continue;

            return next.Node is DocxParagraph ? next : null;
        }

        return null;
    }
}
