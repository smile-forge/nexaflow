using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Odt;
using Nexaflow.Markdown.Odt.Stages;

using static Nexaflow.Markdown.Odt.Stages.OdtNames;

namespace Nexaflow.Markdown.Engine.Odt;

/// <summary>What a piece of an OpenDocument is to an edit.</summary>
internal enum OdtPieceKind
{
    /// <summary>Characters drawn as they are written, any of which can be taken alone.</summary>
    Letters,

    /// <summary>Something drawn that goes whole: a reference, a run of white space drawn as one space, a tab, a line broken, spaces written as <c>text:s</c>.</summary>
    Whole,

    /// <summary>Where one paragraph ends and the next begins, in the same holder — which taken joins them.</summary>
    Mark,

    /// <summary>Where one paragraph ends and the next begins across what no edit takes apart — a table's cells, a list into its own item's list.</summary>
    Stop,
}

/// <summary>
/// One piece of an OpenDocument an edit can take or write beside: what it is, the stretch of source it is written as, the part it was read
/// from, and what it reads as — and, for the end of a paragraph, the two paragraphs it stands between.
/// </summary>
internal readonly record struct OdtPiece(OdtPieceKind Kind, int Start, int End, ContentPart Part, string Reads)
{
    /// <summary>For a <see cref="OdtPieceKind.Mark"/>: the paragraph ending, and the one beginning.</summary>
    public (ContentPart Ending, ContentPart Beginning)? Joins { get; init; }
}

/// <summary>
/// An OpenDocument as the pieces an edit takes: what its paragraphs draw, and where each paragraph ends — every tag, every attribute, every
/// style left exactly as it was written, which is what keeps the XML well-formed and its look where it was.
/// </summary>
internal static class OdtDrawn
{
    /// <summary>The pieces of <paramref name="root"/> written anywhere from <paramref name="from"/> to <paramref name="to"/>, in order.</summary>
    public static List<OdtPiece> Within(ContentPart root, int from, int to)
    {
        var pieces = new List<OdtPiece>();

        foreach (var piece in All(root))
        {
            if (piece.End < from || piece.Start > to) continue;
            if (piece.End == from && piece.Kind != OdtPieceKind.Letters && piece.Start != piece.End) continue;
            if (piece.Start == to && piece.Start != piece.End) continue;

            pieces.Add(piece);
        }

        return pieces;
    }

    /// <summary>The last piece of <paramref name="root"/> that starts before <paramref name="offset"/>, or null.</summary>
    public static OdtPiece? Before(ContentPart root, int offset)
    {
        OdtPiece? found = null;

        foreach (var piece in All(root))
        {
            if (piece.Start >= offset) break;
            found = piece;
        }

        return found;
    }

    /// <summary>The first piece of <paramref name="root"/> that ends after <paramref name="offset"/>, or null.</summary>
    public static OdtPiece? After(ContentPart root, int offset)
    {
        foreach (var piece in All(root))
            if (piece.End > offset) return piece;

        return null;
    }

    /// <summary>The paragraph — <c>text:p</c> or <c>text:h</c> — whose inside holds <paramref name="offset"/>, or null where none does.</summary>
    public static ContentPart? Paragraph(ContentPart root, int offset) => Path(root, offset).LastOrDefault(part => IsParagraph(part));

    /// <summary>
    /// The elements whose inside holds <paramref name="offset"/>, outermost first — between the end of each one's opening tag and the start
    /// of its closing tag.
    /// </summary>
    public static List<ContentPart> Path(ContentPart root, int offset)
    {
        var path = new List<ContentPart>();

        for (var part = root; ;)
        {
            ContentPart? inner = null;

            foreach (var child in part.Children)
            {
                if (child.Derived || child.Node is not OdtElementNode) continue;

                var (open, close) = Tags(child);
                var from = open?.End ?? child.Start;
                var to = close?.Start ?? child.End;

                if (from <= offset && offset <= to && !(open is not null && close is null && Empty(open)))
                {
                    inner = child;
                    break;
                }
            }

            if (inner is null) return path;

            path.Add(inner);
            part = inner;
        }
    }

    public static bool IsParagraph(ContentPart part) => part.Node is OdtElementNode element && (element.Is(Text.P) || element.Is(Text.H));

    /// <summary>An element's opening and closing tags, as parts.</summary>
    public static (ContentPart? Open, ContentPart? Close) Tags(ContentPart element)
    {
        ContentPart? open = null, close = null;

        foreach (var child in element.Children)
        {
            if (child.Derived || child.Kind != OdtKinds.Tag) continue;
            if (child.Role == Roles.Open && open is null) open = child;
            else if (child.Role == Roles.Close) close = child;
        }

        return (open, close);
    }

    private static bool Empty(ContentPart open) => open.Children.LastOrDefault(child => !child.Derived)?.Text == "/>";

    // ── Every piece ─────────────────────────────────────────────────────────

    /// <summary>Every piece of <paramref name="root"/>, in the order written: each paragraph's drawn pieces, and between paragraphs the ends of them.</summary>
    public static IEnumerable<OdtPiece> All(ContentPart root)
    {
        ContentPart? last = null;

        foreach (var paragraph in Paragraphs(root))
        {
            if (last is not null) yield return Between(last, paragraph);

            foreach (var piece in Drawn(paragraph)) yield return piece;

            last = paragraph;
        }
    }

    /// <summary>The paragraphs of the document's flows in the order written — each note, frame and comment's paragraphs where they stand among the text's.</summary>
    private static IEnumerable<ContentPart> Paragraphs(ContentPart holder)
    {
        foreach (var child in holder.Children)
        {
            if (child.Derived || child.Node is not OdtElementNode element) continue;

            if (element.Is(Text.P) || element.Is(Text.H))
            {
                yield return child;
                continue;
            }

            // A document's styles part and its master pages hold no text anybody edits here.
            if (element.Is(Office.Styles) || element.Is(Office.AutomaticStyles) || element.Is(Office.FontFaceDecls) || element.Is(Office.Meta)
                || element.Is(Office.Settings) || element.Is(Office.Scripts) || element.Is(Office.MasterStyles) || element.Is(Text.TrackedChanges))
                continue;

            foreach (var inner in Paragraphs(child)) yield return inner;
        }
    }

    /// <summary>What a paragraph draws, as the pieces an edit takes — what a note, a frame or a comment in it holds left to their own paragraphs.</summary>
    private static IEnumerable<OdtPiece> Drawn(ContentPart holder)
    {
        foreach (var part in holder.Children)
        {
            if (part.Derived || part.Kind == OdtKinds.Tag) continue;

            switch (part.Kind)
            {
                case OdtKinds.Words:
                    yield return new OdtPiece(OdtPieceKind.Letters, part.Start, part.End, part, part.Text);
                    continue;

                case OdtKinds.Gap when part.Role != Roles.Silent:
                    yield return new OdtPiece(OdtPieceKind.Whole, part.Start, part.End, part, " ");
                    continue;

                case OdtKinds.Reference:
                    yield return new OdtPiece(OdtPieceKind.Whole, part.Start, part.End, part, ResolveNames.Spelled(part.Node));
                    continue;
            }

            if (part.Node is not OdtElementNode element) continue;

            if (element.Is(Text.S))
                yield return new OdtPiece(OdtPieceKind.Whole, part.Start, part.End, part, new string(' ', int.TryParse(element[Text.C], out var c) ? Math.Max(c, 1) : 1));
            else if (element.Is(Text.Tab))
                yield return new OdtPiece(OdtPieceKind.Whole, part.Start, part.End, part, "\t");
            else if (element.Is(Text.LineBreak))
                yield return new OdtPiece(OdtPieceKind.Whole, part.Start, part.End, part, "\u2028");
            else if (element.Is(Text.Note) || element.Is(Office.Annotation) || Shaped(element.Name))
                yield return new OdtPiece(OdtPieceKind.Whole, part.Start, part.End, part, string.Empty);
            else
                foreach (var inner in Drawn(part)) yield return inner;
        }
    }

    /// <summary>
    /// What stands between two paragraphs, as an edit takes it: an end that joins them, where they end and begin in holders alike — the same
    /// paragraph kind's holders, nothing else written between them — else a stop no edit takes.
    /// </summary>
    private static OdtPiece Between(ContentPart ending, ContentPart beginning)
    {
        var (_, close) = Tags(ending);
        var (open, _) = Tags(beginning);

        var start = close?.Start ?? ending.End;
        var end = open?.End ?? beginning.Start;

        if (close is null || open is null || end < start) return new OdtPiece(OdtPieceKind.Stop, start, Math.Max(start, end), ending, "\n");

        // Up from each to the holder they share, the holders either side must be alike, and nothing but tags and white space between them.
        var up = Upwards(ending);
        var down = Upwards(beginning);
        var shared = up.FirstOrDefault(part => down.Contains(part));
        if (shared is null) return new OdtPiece(OdtPieceKind.Stop, start, end, ending, "\n");

        var left = up.TakeWhile(part => part != shared).ToList();
        var right = down.TakeWhile(part => part != shared).ToList();

        var alike = left.Count == right.Count
            && left.Zip(right).Skip(1).All(pair => Name(pair.First) == Name(pair.Second))
            && left.Zip(right).Skip(1).All(pair => Last(pair.First, left[left.IndexOf(pair.First) - 1]) && First(pair.Second, right[right.IndexOf(pair.Second) - 1]))
            && Quiet(shared, left[^1], right[^1]);

        var kind = alike && Joinable(left) ? OdtPieceKind.Mark : OdtPieceKind.Stop;
        return new OdtPiece(kind, start, end, ending, "\n") { Joins = (ending, beginning) };
    }

    /// <summary><paramref name="part"/> and every element above it, nearest first.</summary>
    private static List<ContentPart> Upwards(ContentPart part)
    {
        var up = new List<ContentPart>();
        for (var at = part; at is not null; at = at.Parent) up.Add(at);

        return up;
    }

    private static OdtName? Name(ContentPart part) => (part.Node as OdtElementNode)?.Name;

    /// <summary>Whether the holders a join would fold together may be: lists' items and the lists holding them, never a table's cells or rows.</summary>
    private static bool Joinable(List<ContentPart> holders) =>
        holders.Skip(1).All(holder => Name(holder) is { } name && (name == Text.ListItem || name == Text.List || name == Text.ListHeader));

    /// <summary>Whether <paramref name="inner"/> is the last thing <paramref name="holder"/> holds, white space aside.</summary>
    private static bool Last(ContentPart holder, ContentPart inner) =>
        holder.Children.LastOrDefault(child => !child.Derived && child.Kind != OdtKinds.Tag && !Blank(child)) == inner;

    /// <summary>Whether <paramref name="inner"/> is the first thing <paramref name="holder"/> holds, white space aside.</summary>
    private static bool First(ContentPart holder, ContentPart inner) =>
        holder.Children.FirstOrDefault(child => !child.Derived && child.Kind != OdtKinds.Tag && !Blank(child)) == inner;

    /// <summary>Whether nothing but white space stands between <paramref name="ending"/> and <paramref name="beginning"/> in <paramref name="holder"/>.</summary>
    private static bool Quiet(ContentPart holder, ContentPart ending, ContentPart beginning)
    {
        var between = false;

        foreach (var child in holder.Children)
        {
            if (child == ending) { between = true; continue; }
            if (child == beginning) return true;
            if (between && !child.Derived && !Blank(child)) return false;
        }

        return false;
    }

    private static bool Blank(ContentPart part) => part.Kind == OdtKinds.Text && string.IsNullOrWhiteSpace(part.Text);
}
