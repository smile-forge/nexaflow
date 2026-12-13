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
/// Where an edit writes: <see cref="At"/> — and where that is the one place of a paragraph written shut, <c>&lt;text:p …/&gt;</c>, the
/// paragraph, which what is written there opens.
/// </summary>
internal readonly record struct OdtPlace(int At, ContentPart? Opens);

/// <summary>
/// An OpenDocument as the pieces an edit takes: what its paragraphs draw, and where each paragraph ends — every tag, every attribute, every
/// style left exactly as it was written, which is what keeps the XML well-formed and its look where it was.
/// </summary>
internal static class OdtDrawn
{
    /// <summary>
    /// The pieces of <paramref name="root"/> written anywhere from <paramref name="from"/> to <paramref name="to"/>, in order — walked from
    /// <paramref name="from"/> (<see cref="OnwardFrom"/>) and no further than <paramref name="to"/>, so what it costs is what the stretch holds.
    /// </summary>
    public static List<OdtPiece> Within(ContentPart root, int from, int to)
    {
        var pieces = new List<OdtPiece>();

        foreach (var piece in OnwardFrom(root, from))
        {
            // Pieces come in the order they start, so once one starts past the stretch every one after it does.
            if (piece.Start > to) break;
            if (piece.End < from) continue;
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

        foreach (var piece in OnwardFrom(root, offset))
        {
            if (piece.Start >= offset) break;
            found = piece;
        }

        return found;
    }

    /// <summary>The first piece of <paramref name="root"/> that ends after <paramref name="offset"/>, or null.</summary>
    public static OdtPiece? After(ContentPart root, int offset)
    {
        foreach (var piece in OnwardFrom(root, offset))
            if (piece.End > offset) return piece;

        return null;
    }

    /// <summary>The paragraph — <c>text:p</c> or <c>text:h</c> — whose inside holds <paramref name="offset"/>, or null where none does.</summary>
    public static ContentPart? Paragraph(ContentPart root, int offset) => Path(root, offset).LastOrDefault(part => IsParagraph(part));

    /// <summary>
    /// The elements whose inside holds <paramref name="offset"/>, outermost first — between the end of each one's opening tag and the start
    /// of its closing tag; for a paragraph written shut, where its tag shuts.
    /// </summary>
    public static List<ContentPart> Path(ContentPart root, int offset)
    {
        var path = new List<ContentPart>();

        for (var part = root; ;)
        {
            ContentPart? inner = null;

            // Only a child standing over the offset can hold it — one ending before it or starting after it cannot — so the search starts at the
            // first reaching it and stops past it, never reading the tags of the rest, nor making their parts.
            for (var at = FirstPartReaching(part, offset); at < part.ChildCount && part.ChildSpan(at).Start <= offset; at++)
            {
                var child = part.ChildAt(at);
                if (child.Derived || child.Node is not OdtElementNode) continue;

                var (open, close) = Tags(child);

                // A paragraph written shut holds one place, where its tag shuts; anything else written shut holds none.
                if (close is null && open is not null && Closer(open) is { } closer)
                {
                    if (offset != closer.Start || !IsParagraph(child)) continue;

                    inner = child;
                    break;
                }

                var from = open?.End ?? child.Start;
                var to = close?.Start ?? child.End;

                if (from <= offset && offset <= to)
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
        // Its opening tag is the first it holds, its closing tag the last: each looked for from its own end, so an element holding thousands of
        // others — the text, a long list — makes parts for its tags and none of what stands between them.
        var held = element.Node.Children;
        ContentPart? open = null, close = null;

        for (var at = 0; at < held.Count && open is null; at++)
            if (Tag(held[at], Roles.Open) && element.ChildAt(at) is { Derived: false } part) open = part;

        for (var at = held.Count - 1; at >= 0 && close is null; at--)
            if (Tag(held[at], Roles.Close) && element.ChildAt(at) is { Derived: false } part) close = part;

        return (open, close);

        static bool Tag(ContentNode node, string role) => !node.IsDerived && node.Kind == OdtKinds.Tag && node.Role == role;
    }

    /// <summary>The <c>/&gt;</c> <paramref name="element"/> is written shut with — <c>&lt;text:p …/&gt;</c> — or null where it closes with a tag of its own.</summary>
    public static ContentPart? Shut(ContentPart element)
    {
        var (open, close) = Tags(element);
        return close is null && open is not null ? Closer(open) : null;
    }

    /// <summary>The tag closing <paramref name="element"/>: its own, or for one written shut, the closing tag its name would have.</summary>
    public static string Closing(ContentPart element) => Tags(element).Close?.Print() ?? $"</{Named(element)}>";

    /// <summary>The tag opening <paramref name="element"/> as written — one written shut as the opening tag it would have, so something may follow it.</summary>
    public static string Opening(ContentPart element)
    {
        if (Tags(element).Open is not { } open) return $"<{Named(element)}>";

        var printed = open.Print();
        return Closer(open) is not null && printed.EndsWith("/>", StringComparison.Ordinal) ? printed[..^2] + ">" : printed;
    }

    /// <summary><paramref name="element"/>'s name as its tag writes it.</summary>
    private static string Named(ContentPart element) =>
        Tags(element).Open?.Children.FirstOrDefault(child => child.Kind == OdtKinds.Name)?.Text ?? "text:p";

    /// <summary>
    /// Where an edit at <paramref name="at"/> writes — or null where nothing may be written there. A reader's words go in a paragraph, among its
    /// own words or those of what holds words in it: a span, a link, a stretch of metadata, a ruby's base. At the edge of anything else a paragraph
    /// holds — a field, whose words its application writes again; a note, a frame or a shape, whose words are paragraphs of their own — the place
    /// is taken out past that edge, as a word processor writes beside a field rather than in it; anywhere further in, nothing is written.
    /// </summary>
    public static OdtPlace? Writing(ContentPart root, int at)
    {
        while (true)
        {
            var path = Path(root, at);
            var paragraph = path.FindLastIndex(IsParagraph);
            if (paragraph < 0) return null;

            var foreign = path.FindIndex(paragraph + 1, part => !HoldsLetters(part));
            if (foreign < 0) return new OdtPlace(at, Shut(path[paragraph]) is null ? null : path[paragraph]);

            // Out past the edge it stands at — each step out leaves one element, so this ends.
            var holder = path[foreign];
            if (!Says(holder, holder.Start, at)) at = holder.Start;
            else if (!Says(holder, at, holder.End)) at = holder.End;
            else return null;
        }
    }

    /// <summary>Whether a reader's words may be written in <paramref name="element"/>: a paragraph, or what holds words in one as its own.</summary>
    private static bool HoldsLetters(ContentPart element) =>
        element.Node is OdtElementNode node
        && (node.Is(Text.P) || node.Is(Text.H) || node.Is(Text.Span) || node.Is(Text.A) || node.Is(Text.Meta) || node.Is(Text.RubyBase));

    /// <summary>Whether anything <paramref name="holder"/> holds is drawn between <paramref name="from"/> and <paramref name="to"/>.</summary>
    private static bool Says(ContentPart holder, int from, int to)
    {
        foreach (var part in holder.Children)
        {
            if (part.Derived || part.Kind == OdtKinds.Tag || part.End <= from || part.Start >= to) continue;

            if (part.Kind is OdtKinds.Words or OdtKinds.Reference || (part.Kind == OdtKinds.Gap && part.Role != Roles.Silent) || (part.Kind == OdtKinds.Text && !Blank(part)))
                return true;

            if (part.Node is OdtElementNode element && (element.Is(Text.S) || element.Is(Text.Tab) || element.Is(Text.LineBreak) || Says(part, from, to)))
                return true;
        }

        return false;
    }

    /// <summary>The <c>/&gt;</c> an opening tag is shut with, where it is written shut — or null.</summary>
    private static ContentPart? Closer(ContentPart open) => open.Children.LastOrDefault(child => !child.Derived) is { Text: "/>" } closer ? closer : null;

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

    /// <summary>
    /// The pieces <see cref="All"/> gives, in the same order, from the paragraph ending before <paramref name="offset"/> on — made only as far as
    /// the caller reads. Every piece standing at or after <paramref name="offset"/>, the one ending there, and the last starting before it are
    /// among them: the paragraph before ends short of it, and what comes between that paragraph and the next starts where it ends. What is written
    /// further back is never walked, so asking about a place costs what is written near it rather than the whole document.
    /// </summary>
    public static IEnumerable<OdtPiece> OnwardFrom(ContentPart root, int offset)
    {
        var last = ParagraphBefore(root, offset);
        if (last is not null)
            foreach (var piece in Drawn(last)) yield return piece;

        foreach (var paragraph in ParagraphsOnward(root, offset))
        {
            if (last is not null) yield return Between(last, paragraph);

            foreach (var piece in Drawn(paragraph)) yield return piece;

            last = paragraph;
        }
    }

    /// <summary>
    /// The paragraphs <see cref="Paragraphs"/> gives of <paramref name="holder"/>, from the first ending at or after <paramref name="offset"/> on:
    /// what holds them is found by where it stands, never walked past.
    /// </summary>
    private static IEnumerable<ContentPart> ParagraphsOnward(ContentPart holder, int offset)
    {
        for (var at = FirstPartReaching(holder, offset); at < holder.ChildCount; at++)
        {
            var child = holder.ChildAt(at);
            if (child.Derived || child.Node is not OdtElementNode element) continue;

            if (IsParagraph(child))
            {
                yield return child;
                continue;
            }

            if (HoldsNoText(element)) continue;

            foreach (var inner in ParagraphsOnward(child, offset)) yield return inner;
        }
    }

    /// <summary>
    /// The last paragraph <see cref="Paragraphs"/> gives of <paramref name="root"/> that ends before <paramref name="offset"/>, or null: down the
    /// holders <paramref name="offset"/> stands in, the nearest one before at each — one found further in coming later than any further out.
    /// </summary>
    private static ContentPart? ParagraphBefore(ContentPart root, int offset)
    {
        ContentPart? found = null;

        for (var holder = root; holder is not null;)
        {
            var reaching = FirstPartReaching(holder, offset);

            for (var at = reaching - 1; at >= 0; at--)
                if (LastParagraphIn(holder.ChildAt(at)) is { } before)
                {
                    found = before;
                    break;
                }

            holder = reaching < holder.ChildCount && holder.ChildAt(reaching) is { Derived: false, Node: OdtElementNode element } next
                     && !IsParagraph(next) && !HoldsNoText(element)
                ? next
                : null;
        }

        return found;
    }

    /// <summary>The last paragraph <see cref="Paragraphs"/> would give of <paramref name="part"/> — the part itself where it is one — or null.</summary>
    private static ContentPart? LastParagraphIn(ContentPart part)
    {
        if (part.Derived || part.Node is not OdtElementNode element) return null;
        if (IsParagraph(part)) return part;
        if (HoldsNoText(element)) return null;

        for (var at = part.ChildCount - 1; at >= 0; at--)
            if (LastParagraphIn(part.ChildAt(at)) is { } found) return found;

        return null;
    }

    /// <summary>
    /// The first of <paramref name="holder"/>'s parts ending at or after <paramref name="offset"/> — its count where none does — found by halves from
    /// where each stands (<see cref="ContentPart.ChildSpan"/>), making none of them: a part's children stand one after another in the order written,
    /// so where they end only grows.
    /// </summary>
    private static int FirstPartReaching(ContentPart holder, int offset)
    {
        var (low, high) = (0, holder.ChildCount);

        while (low < high)
        {
            var middle = (low + high) >>> 1;
            var (start, length) = holder.ChildSpan(middle);
            if (start + length < offset) low = middle + 1;
            else high = middle;
        }

        return low;
    }

    /// <summary>What holds no text anybody edits here: a document's styles, its fonts, its settings and its scripts, its master pages, and the changes it tracks.</summary>
    private static bool HoldsNoText(OdtElementNode element) =>
        element.Is(Office.Styles) || element.Is(Office.AutomaticStyles) || element.Is(Office.FontFaceDecls) || element.Is(Office.Meta)
        || element.Is(Office.Settings) || element.Is(Office.Scripts) || element.Is(Office.MasterStyles) || element.Is(Text.TrackedChanges);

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

            if (HoldsNoText(element)) continue;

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
        var ends = Inner(ending);
        var begins = Inner(beginning);

        var start = ends?.To ?? Tags(ending).Close?.Start ?? ending.End;
        var end = begins?.From ?? Tags(beginning).Open?.End ?? beginning.Start;

        if (ends is null || begins is null || end < start) return new OdtPiece(OdtPieceKind.Stop, start, Math.Max(start, end), ending, "\n");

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

    /// <summary>Where a paragraph's words are written: between its tags, or for one written shut, the one place where its tag shuts — null where it has neither.</summary>
    private static (int From, int To)? Inner(ContentPart paragraph)
    {
        if (Shut(paragraph) is { } closer) return (closer.Start, closer.Start);

        var (open, close) = Tags(paragraph);
        return open is not null && close is not null ? (open.End, close.Start) : null;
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
        // Both are among what it holds, so only what stands between them by where they come is read — never the rest of a holder of thousands.
        if (!ReferenceEquals(ending.Parent, holder) || !ReferenceEquals(beginning.Parent, holder)) return false;
        if (beginning.Order < ending.Order) return true;

        for (var at = ending.Order + 1; at < beginning.Order; at++)
            if (holder.ChildAt(at) is { Derived: false } child && !Blank(child)) return false;

        return true;
    }

    private static bool Blank(ContentPart part) => part.Kind == OdtKinds.Text && string.IsNullOrWhiteSpace(part.Text);
}
