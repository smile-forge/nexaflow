using System.Text;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine.Editing;

namespace Nexaflow.Markdown.Engine.Docx;

/// <summary>
/// What an edit means in a Word document: the words a reader writes in it, kept among markup nobody writes by hand.
///
/// <para>
/// <strong>Only what is drawn is written in.</strong> What is typed goes where the caret stands — into the words of the run there, beside a
/// tab or a drawing in a run as words of their own, or as a run of its own between runs, set as the run before it — spelled as markup spells
/// it (<see cref="DocxSpelling"/>). What is taken back is a drawn character, an element drawn as one (a tab, a break, a drawing), or a
/// paragraph's end, which joins it to the next as Word joins them: the paragraph left takes the properties of the one whose end is kept.
/// </para>
/// <para>
/// <strong>Enter ends the paragraph</strong>: every element the caret stands in is closed, the paragraph ended and a new one opened set as
/// this one was, and the elements reopened — so a paragraph ended inside a link goes on inside the link. A section ending at the paragraph
/// ends at the second half. Shift+Enter breaks the line inside the paragraph (<c>w:br</c>).
/// </para>
/// <para>
/// <strong>Formatting is set by splitting runs</strong>: Ctrl+B, Ctrl+I and Ctrl+U set what is picked out — or the word the caret is in —
/// strong, emphasised or underlined, or back where it all already is, each run cut where what is picked out starts and ends and the property
/// written into the runs between.
/// </para>
/// <para>
/// <strong>A table stays a table</strong>, and a story stays a story: a change that would take the end of a cell, a row or a story is not made.
/// </para>
/// </summary>
internal sealed class DocxEdits : IContentLanguage, IOnEdit, IOnMove
{
    public static DocxEdits Instance { get; } = new();

    /// <inheritdoc/>
    public bool ReadsAsDrawn => true;

    /// <inheritdoc/>
    public bool ChosenByLetter => true;

    /// <inheritdoc/>
    public IOnEdit OnEdit => this;

    /// <inheritdoc/>
    public IOnMove OnMove => this;

    /// <summary>Copied, cut and pasted as any document is: the engine copies the words drawn, and what is pasted is written as typed words are.</summary>
    public ClipboardOffers Clipboard(ContentAsk ask) => ClipboardOffers.All;

    /// <summary>No buttons in a paragraph's corner: a document's blocks are read, not handled.</summary>
    public BlockCorner Corner(ContentAsk ask) => BlockCorner.None;

    /// <inheritdoc/>
    public IReadOnlyList<MiniRibbonControl> Ribbon(ContentAsk ask) => DocxRibbon.Of(ask);

    /// <inheritdoc/>
    public ContentChange? Edit(ContentEdit edit) => edit.Kind switch
    {
        EditKind.Pasting or EditKind.Typing or EditKind.Dropping => Written(edit.State, edit.Root, edit.Text),
        EditKind.Settling => Written(edit.State, edit.Root, edit.Text),
        EditKind.Breaking => Written(edit.State, edit.Root, DocxSpelling.LineBreak.ToString()),
        EditKind.Tabbing => Written(edit.State, edit.Root, "\t"),
        EditKind.Erasing => Taken(edit, forward: false),
        EditKind.Deleting => Taken(edit, forward: true),
        EditKind.Emboldening => Toggled(edit.State, edit.Root, "b", look => look.Bold == true),
        EditKind.Emphasising => Toggled(edit.State, edit.Root, "i", look => look.Italic == true),
        _ => null,
    };

    /// <summary>What is picked out, carried as the engine carries a selection.</summary>
    public ContentLift Lift(ContentGrip grip) => ContentLift.Selection;

    /// <summary>What is carried, let go somewhere else: its words written where it was let go, and taken from where they were.</summary>
    public ContentChange? Move(ContentMove move)
    {
        var state = move.State;
        if (move.Carry is not null || move.Carried.Count == 0) return ContentChange.Stay(state);

        var to = move.To;
        if (move.Carried.Any(range => range.Start < to && to < range.End)) return ContentChange.Stay(state);

        var root = move.Root;
        if (Cleared(root, move.Carried, out var words) is not { } taken || words.Length == 0) return ContentChange.Stay(state);
        if (Inserted(root, to, words) is not { } written) return ContentChange.Stay(state);

        var writes = taken.Concat(written.Writes).OrderBy(write => write.Start).ThenBy(write => write.Length).ToList();
        if (Overlapping(writes)) return ContentChange.Stay(state);

        var change = new ContentChange(writes, 0);
        var end = change.Carried(to, leansAfter: true);
        return change with { Caret = end };
    }

    // ── Writing ─────────────────────────────────────────────────────────────

    /// <summary>
    /// <paramref name="words"/> written where the caret of <paramref name="state"/> is, or in place of what it picks out — what a key, a paste
    /// and the assistant write alike (<see cref="DocxParagraphUnits"/>). Each line feed in them ends a paragraph.
    /// </summary>
    internal static ContentChange Written(EditState state, ContentPart root, string words)
    {
        if (words.Length == 0) return ContentChange.Stay(state);

        words = words.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

        var taken = new List<ContentWrite>();
        var at = Math.Clamp(state.Caret, 0, state.Document.Length);
        if (state.HasSelection)
        {
            if (Cleared(root, state.Selection, out _) is not { } cleared) return ContentChange.Stay(state);

            taken = cleared;
            at = state.Selection.Min(range => range.Start);
        }

        if (Inserted(root, at, words) is not { } written) return ContentChange.Stay(state);

        // What is taken where the words go is part of the same write, so the two never overlap.
        var writes = taken.Where(write => write.End <= at || write.Start >= at).Concat(written.Writes)
                          .OrderBy(write => write.Start).ThenBy(write => write.Length).ToList();
        if (Overlapping(writes)) return ContentChange.Stay(state);

        var change = new ContentChange(writes, 0);
        var caret = change.Carried(at, leansAfter: false) + written.CaretAfter;
        return change with { Caret = caret };
    }

    /// <summary>The writes that put <paramref name="words"/> in at <paramref name="at"/>, and how far past <paramref name="at"/> the caret ends up.</summary>
    private sealed record Insertion(List<ContentWrite> Writes, int CaretAfter);

    /// <summary>
    /// What writes <paramref name="words"/> in at <paramref name="at"/>: inside the words of a run; beside an element of a run, as words of their
    /// own; between runs, as a run of its own set as the run before it; each line feed ending the paragraph and opening one set as it was.
    /// Null where nothing can be written there.
    /// </summary>
    private static Insertion? Inserted(ContentPart root, int at, string words)
    {
        if (DocxDrawn.Holding(root, at) is not { } paragraph) return null;

        var prefix = DocxSpelling.Prefix(paragraph);
        var (place, chain) = Place(paragraph, at);
        if (place is null) return null;

        // An equation's words hold letters alone: a tab, a break or a paragraph's end has nowhere to go in them.
        if (words.IndexOfAny(['\t', '\n', '\v', DocxSpelling.LineBreak]) >= 0 && chain.Exists(part => part.Node is DocxElement { Space: DocxSpaces.M }))
            return null;

        var lines = words.Split('\n');
        var spelled = new StringBuilder();
        var writes = new List<ContentWrite>();
        var caretAfter = 0;

        // How the words are opened and closed where they go.
        var (open, close) = place.Value switch
        {
            Where.InWords => (string.Empty, string.Empty),
            Where.InRun => ($"<{prefix}:t xml:space=\"preserve\">", $"</{prefix}:t>"),
            Where.InParagraph => ($"<{prefix}:r>{RunProperties(chain, paragraph, at)}<{prefix}:t xml:space=\"preserve\">", $"</{prefix}:t></{prefix}:r>"),
            _ => (string.Empty, string.Empty),
        };

        if (place == Where.ClosedParagraph)
        {
            // A paragraph written as one tag holds nothing: it is written again whole, opened and closed round the words.
            var properties = string.Empty;
            var head = DocxDrawn.Reopening(paragraph);
            spelled.Append(head).Append($"<{prefix}:r><{prefix}:t xml:space=\"preserve\">");
            caretAfter = spelled.Length;
            for (var line = 0; line < lines.Length; line++)
            {
                if (line > 0) spelled.Append($"</{prefix}:t></{prefix}:r></{prefix}:p><{prefix}:p>{properties}<{prefix}:r><{prefix}:t xml:space=\"preserve\">");
                spelled.Append(DocxSpelling.Words(lines[line], prefix));
            }

            caretAfter = spelled.Length;
            spelled.Append($"</{prefix}:t></{prefix}:r></{prefix}:p>");
            writes.Add(new ContentWrite(paragraph.Start, paragraph.Length, spelled.ToString()));
            return new Insertion(writes, caretAfter - paragraph.Length);
        }

        // A paragraph ended where the caret is goes on as this one was: its properties — the section it ends going with its second half.
        var (continued, section) = ParagraphProperties(paragraph);
        if (lines.Length > 1 && section is not null) writes.Add(new ContentWrite(section.Start, section.Length, string.Empty));

        spelled.Append(open);
        for (var line = 0; line < lines.Length; line++)
        {
            if (line > 0)
            {
                spelled.Append(close).Append(Closed(chain));
                spelled.Append($"</{prefix}:p><{prefix}:p>{continued}");
                spelled.Append(Reopened(chain, prefix)).Append(open);
            }

            spelled.Append(DocxSpelling.Words(lines[line], prefix));
        }

        caretAfter = spelled.Length;
        spelled.Append(close);

        writes.Add(new ContentWrite(at, 0, spelled.ToString()));

        // Words written at the edge of a run's words, or with a space at their edge, keep their spaces only where the words say so.
        if (place == Where.InWords && chain.Count > 0 && words.Any(char.IsWhiteSpace) && Unpreserved(chain[0]) is { } tag)
            writes.Add(new ContentWrite(tag.Start, tag.Length, Preserving(tag.Node.Text)));

        return new Insertion([.. writes.OrderBy(write => write.Start)], caretAfter);
    }

    /// <summary>Where words written at a place go.</summary>
    private enum Where
    {
        /// <summary>Inside a run's words — a <c>w:t</c>.</summary>
        InWords,

        /// <summary>In a run, between its elements.</summary>
        InRun,

        /// <summary>In a paragraph — or a link, a change, a field — between runs.</summary>
        InParagraph,

        /// <summary>At a paragraph written as one closed tag.</summary>
        ClosedParagraph,
    }

    /// <summary>
    /// Where <paramref name="at"/> stands in <paramref name="paragraph"/>, and the elements holding it, innermost first, up to the paragraph — or
    /// no place, where words cannot be written there.
    /// </summary>
    private static (Where? Place, List<ContentPart> Chain) Place(ContentPart paragraph, int at)
    {
        var chain = new List<ContentPart>();
        if (DocxDrawn.OneTag(paragraph)) return (Where.ClosedParagraph, chain);

        var holder = paragraph;
        while (true)
        {
            ContentPart? inside = null;
            foreach (var child in holder.Children)
                if (!child.Derived && child.Start < at && at < child.End && child.Node is DocxElement)
                {
                    inside = child;
                    break;
                }

            if (inside is null) break;

            chain.Insert(0, inside);
            holder = inside;
        }

        if (chain.Count == 0) return (at > DocxDrawn.ContentStart(paragraph) - 1 && at <= DocxDrawn.Closing(paragraph) ? Where.InParagraph : null, chain);

        return chain[0].Node switch
        {
            DocxElement { Local: "t" or "delText" or "instrText" } => (chain[0].Node is DocxElement { Local: "t" } ? Where.InWords : null, chain),
            DocxRun => (Where.InRun, chain),
            DocxElement { Local: "hyperlink" or "ins" or "moveTo" or "fldSimple" or "smartTag" or "customXml" or "sdtContent" or "dir" or "bdo" } => (Where.InParagraph, chain),
            _ => (null, chain),
        };
    }

    /// <summary>The run properties a run written at <paramref name="at"/> takes: the run before it, else the run after, else the paragraph mark's.</summary>
    private static string RunProperties(List<ContentPart> chain, ContentPart paragraph, int at)
    {
        var holder = chain.Count > 0 ? chain[0] : paragraph;
        ContentPart? before = null, after = null;
        foreach (var child in holder.Children)
        {
            if (child.Node is not DocxRun) continue;
            if (child.End <= at) before = child;
            else if (child.Start >= at && after is null) after = child;
        }

        var run = before ?? after;
        if (run?.Children.FirstOrDefault(part => part.Node is DocxElement { Local: "rPr" }) is { } properties) return properties.Print();

        // The paragraph mark's own run properties are what a run written into an empty paragraph is set in.
        var mark = paragraph.Children.FirstOrDefault(part => part.Node is DocxElement { Local: "pPr" })?.Children
                            .FirstOrDefault(part => part.Node is DocxElement { Local: "rPr" });
        return mark?.Print() ?? string.Empty;
    }

    /// <summary>A paragraph's properties as written — without the section it ends — and that section's properties, where it ends one.</summary>
    private static (string Properties, ContentPart? Section) ParagraphProperties(ContentPart paragraph)
    {
        var properties = paragraph.Children.FirstOrDefault(part => part.Node is DocxElement { Space: DocxSpaces.W, Local: "pPr" });
        if (properties is null) return (string.Empty, null);

        var section = properties.Children.FirstOrDefault(part => part.Node is DocxElement { Local: "sectPr" });
        return (properties.Print(), section);
    }

    /// <summary>The end tags closing every element of <paramref name="chain"/>, innermost first, up to the paragraph.</summary>
    private static string Closed(List<ContentPart> chain)
    {
        var closed = new StringBuilder();
        foreach (var element in chain) closed.Append("</").Append(DocxMarkup.NameOf(Tag(element))).Append('>');

        return closed.ToString();
    }

    /// <summary>
    /// What opens again every element of <paramref name="chain"/>, outermost first: each as its start tag was written — a run with its
    /// properties, a run's words keeping their spaces.
    /// </summary>
    private static string Reopened(List<ContentPart> chain, string prefix)
    {
        var opened = new StringBuilder();
        for (var at = chain.Count - 1; at >= 0; at--)
        {
            var element = chain[at];
            if (element.Node is DocxElement { Local: "t" })
            {
                opened.Append($"<{prefix}:t xml:space=\"preserve\">");
                continue;
            }

            opened.Append(Tag(element));
            if (element.Node is DocxRun && element.Children.FirstOrDefault(part => part.Node is DocxElement { Local: "rPr" }) is { } properties)
                opened.Append(properties.Print());
        }

        return opened.ToString();
    }

    private static string Tag(ContentPart element) => element.Children.FirstOrDefault(part => part.Kind == DocxKinds.Tag)?.Node.Text ?? "<w:r>";

    /// <summary>The start tag of a <c>w:t</c> that does not keep its spaces, or null for one that does.</summary>
    private static ContentPart? Unpreserved(ContentPart t)
    {
        if (t.Node is DocxElement element && element.Attribute(DocxSpaces.Xml, "space") == "preserve") return null;

        return t.Children.FirstOrDefault(part => part.Kind == DocxKinds.Tag && part.Role == Roles.Open);
    }

    /// <summary>A start tag written again keeping its element's spaces.</summary>
    private static string Preserving(string tag) =>
        tag.EndsWith("/>", StringComparison.Ordinal) ? tag[..^2] + " xml:space=\"preserve\"/>" : tag[..^1] + " xml:space=\"preserve\">";

    private static bool Overlapping(List<ContentWrite> writes)
    {
        for (var at = 1; at < writes.Count; at++)
            if (writes[at].Start < writes[at - 1].End) return true;

        return false;
    }

    // ── Taking back ─────────────────────────────────────────────────────────

    /// <summary>Backspace and Delete: what is picked out, or else what is drawn on that side of the caret — nothing at the end of a cell or a story.</summary>
    private static ContentChange Taken(ContentEdit edit, bool forward)
    {
        var state = edit.State;
        var root = edit.Root;

        if (state.HasSelection)
        {
            var from = state.Selection.Min(range => range.Start);
            return Cleared(root, state.Selection, out _) is { } cleared ? new ContentChange(cleared, from) : ContentChange.Stay(state);
        }

        var caret = Math.Clamp(state.Caret, 0, state.Document.Length);
        if ((forward ? DocxDrawn.After(root, caret) : DocxDrawn.Before(root, caret)) is not { } piece || piece.Kind == DocxPieceKind.Stop)
            return ContentChange.Stay(state);

        var writes = piece.Kind switch
        {
            DocxPieceKind.Letters => [Letter(piece, caret, forward)],
            DocxPieceKind.End => Joined(piece),
            _ => [new ContentWrite(piece.Start, piece.End - piece.Start, string.Empty)],
        };

        var change = new ContentChange(writes, 0);
        return change with { Caret = change.Carried(caret) };
    }

    /// <summary>The character of a run of words beside the caret — both halves of one written as a surrogate pair — taken back.</summary>
    private static ContentWrite Letter(DocxPiece piece, int caret, bool forward)
    {
        var words = piece.Reads;
        var index = forward ? Math.Max(caret, piece.Start) - piece.Start : Math.Min(caret, piece.End) - piece.Start - 1;
        index = Math.Clamp(index, 0, words.Length - 1);

        var length = 1;
        if (forward && char.IsHighSurrogate(words[index]) && index + 1 < words.Length) length = 2;
        if (!forward && char.IsLowSurrogate(words[index]) && index > 0) { index--; length = 2; }

        return new ContentWrite(piece.Start + index, length, string.Empty);
    }

    /// <summary>
    /// A paragraph's end taken back, joining it to the next as Word does: what is left is one paragraph, set as the second was — the first's
    /// start and properties taken, and its end and the second's start, so the first's words open the second.
    /// </summary>
    private static List<ContentWrite> Joined(DocxPiece end)
    {
        var first = end.Paragraph;
        if (DocxDrawn.Empty(first) || DocxDrawn.Next(first) is not { } second || DocxDrawn.OneTag(second))
            return [new ContentWrite(end.Start, end.End - end.Start, string.Empty)];

        var opened = second.Print()[..(DocxDrawn.ContentStart(second) - second.Start)];
        var head = new ContentWrite(first.Start, DocxDrawn.ContentStart(first) - first.Start, opened);
        var join = new ContentWrite(end.Start, end.End - end.Start, string.Empty);

        return [head, join];
    }

    /// <summary>
    /// The drawn characters and the paragraph ends within <paramref name="ranges"/>, taken — and what they read as — or null where they hold
    /// the end of a cell, a row or a story.
    /// </summary>
    internal static List<ContentWrite>? Cleared(ContentPart root, IReadOnlyList<EditRange> ranges, out string words)
    {
        var writes = new List<ContentWrite>();
        var heads = new List<ContentWrite>();
        var read = new StringBuilder();
        words = string.Empty;

        foreach (var range in ranges.OrderBy(range => range.Start))
        {
            foreach (var piece in DocxDrawn.Within(root, range.Start, range.End))
            {
                if (piece.Kind == DocxPieceKind.Stop && piece.Start >= range.Start && piece.Start < range.End) return null;

                var (start, end) = piece.Kind == DocxPieceKind.Letters
                    ? (Math.Max(piece.Start, range.Start), Math.Min(piece.End, range.End))
                    : (piece.Start, piece.End);



                // A whole element is taken only where what is picked out holds all of it; a paragraph's end where it holds where it starts.
                if (piece.Kind is DocxPieceKind.Letter or DocxPieceKind.Mark or DocxPieceKind.Object && (piece.Start < range.Start || piece.End > range.End)) continue;
                if (piece.Kind == DocxPieceKind.End && (piece.Start < range.Start || piece.Start >= range.End)) continue;
                if (piece.Kind == DocxPieceKind.End)
                {
                    // A paragraph whose opening a join before it took is inside that join, which takes all it holds.
                    if (writes.Count > 0 && writes[^1].Start <= piece.Paragraph.Start && writes[^1].End > piece.Paragraph.Start)
                    {
                        read.Append(piece.Reads);
                        continue;
                    }

                    (start, end, var head) = Joining(piece.Paragraph, range);
                    if (head is { } opened) heads.Add(opened);
                }
                if (end <= start && piece.Kind != DocxPieceKind.End) continue;

                read.Append(piece.Kind == DocxPieceKind.Letters ? piece.Reads.AsSpan(start - piece.Start, end - start) : piece.Reads);

                if (writes.Count > 0 && writes[^1].End >= start)
                    writes[^1] = new ContentWrite(writes[^1].Start, Math.Max(writes[^1].End, end) - writes[^1].Start, string.Empty);
                else
                    writes.Add(new ContentWrite(start, end - start, string.Empty));
            }
        }

        words = read.ToString();
        return heads.Count == 0 ? writes : [.. writes.Concat(heads).OrderBy(write => write.Start)];
    }

    /// <summary>
    /// What taking the end of <paramref name="paragraph"/> takes, where <paramref name="range"/> may take the ends of the paragraphs after it too: all
    /// of them joined into the first paragraph whose end it keeps, in one stretch — so however many ends are picked out, and whatever they are, one
    /// paragraph is left, opened once and closed once, and set as Word sets it, as the one whose end is kept. An empty paragraph goes whole, up to
    /// the one kept. One with words keeps them, opened as the kept one opens (<paramref name="paragraph"/>'s start and properties written again as
    /// its), and runs on into the kept one's words — or, where the kept one is written as one tag and has no end tag to close the words in, keeps its
    /// own end tag and takes what follows up to the kept one's end.
    /// </summary>
    private static (int Start, int End, ContentWrite? Head) Joining(ContentPart paragraph, EditRange range)
    {
        var kept = DocxDrawn.Next(paragraph)!;
        while (DocxDrawn.Ending(kept) is { Kind: DocxPieceKind.End } further && further.Start >= range.Start && further.Start < range.End
               && DocxDrawn.Next(kept) is { } beyond)
            kept = beyond;

        if (DocxDrawn.Empty(paragraph)) return (paragraph.Start, kept.Start, null);

        var opened = DocxDrawn.OneTag(kept) ? DocxDrawn.Reopening(kept) : kept.Print()[..(DocxDrawn.ContentStart(kept) - kept.Start)];
        var head = new ContentWrite(paragraph.Start, DocxDrawn.ContentStart(paragraph) - paragraph.Start, opened);

        return DocxDrawn.OneTag(kept)
            ? (paragraph.End, kept.End, head)
            : (DocxDrawn.Closing(paragraph), DocxDrawn.ContentStart(kept), head);
    }

    // ── Setting ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Ctrl+B, Ctrl+I, Ctrl+U and the formatting bar's switches: what is picked out — or the word the caret is in — set by the run property
    /// <paramref name="local"/>, or unset where all of it already is (<paramref name="isSet"/>).
    /// </summary>
    internal static ContentChange Toggled(EditState state, ContentPart root, string local, Func<DocxRunLook, bool> isSet)
    {
        var ranges = Ranges(state, root);
        if (ranges.Count == 0) return ContentChange.Stay(state);

        var all = Every(root, ranges, isSet);
        return RunsSet(state, root, ranges, run => new Dictionary<string, string?>
        {
            [local] = all ? DocxSpelling.Property(DocxSpelling.Prefix(run), local, "0") : DocxSpelling.Property(DocxSpelling.Prefix(run), local),
        }) ?? ContentChange.Stay(state);
    }

    /// <summary>
    /// Whether every run <paramref name="ranges"/> reach is as <paramref name="isSet"/> says — what a switch shows as on, and what pressing it then
    /// undoes. False where they reach no run.
    /// </summary>
    internal static bool Every(ContentPart root, IReadOnlyList<EditRange> ranges, Func<DocxRunLook, bool> isSet)
    {
        var reached = false;
        foreach (var (run, _, _) in Runs(root, ranges))
        {
            if (!isSet(((DocxRun)run.Node).Look)) return false;
            reached = true;
        }

        return reached;
    }

    /// <summary>What a setting applies to: what is picked out, or the word the caret stands in.</summary>
    internal static IReadOnlyList<EditRange> Ranges(EditState state, ContentPart root) =>
        Ranges(state.HasSelection ? state.Selection : [], state.Caret, root);

    /// <summary>What a setting applies to: <paramref name="selection"/> where it picks anything out, else the word <paramref name="caret"/> stands in.</summary>
    internal static IReadOnlyList<EditRange> Ranges(IReadOnlyList<EditRange> selection, int caret, ContentPart root)
    {
        if (selection.Any(range => range.Length > 0)) return selection;

        return Word(root, caret) is { } word ? [word] : [];
    }

    /// <summary>The word the caret stands in — letters and digits either side of it in the words it is written in — or null.</summary>
    private static EditRange? Word(ContentPart root, int caret)
    {
        foreach (var piece in DocxDrawn.Within(root, caret - 1, caret + 1))
        {
            if (piece.Kind != DocxPieceKind.Letters || caret < piece.Start || caret > piece.End) continue;

            var start = caret - piece.Start;
            var end = start;
            while (start > 0 && char.IsLetterOrDigit(piece.Reads[start - 1])) start--;
            while (end < piece.Reads.Length && char.IsLetterOrDigit(piece.Reads[end])) end++;

            if (end > start) return new EditRange(piece.Start + start, end - start);
        }

        return null;
    }

    /// <summary>Every run <paramref name="ranges"/> reaches into, with the stretch of it they reach.</summary>
    internal static IEnumerable<(ContentPart Run, int From, int To)> Runs(ContentPart root, IReadOnlyList<EditRange> ranges)
    {
        foreach (var range in ranges.OrderBy(range => range.Start))
            foreach (var piece in DocxDrawn.Within(root, range.Start, range.End))
            {
                if (piece.Run is not { Node: DocxRun } run || piece.Kind is DocxPieceKind.End or DocxPieceKind.Stop) continue;

                var (from, to) = piece.Kind == DocxPieceKind.Letters
                    ? (Math.Max(piece.Start, range.Start), Math.Min(piece.End, range.End))
                    : (piece.Start, piece.End);
                if (to <= from || (piece.Kind != DocxPieceKind.Letters && (piece.Start < range.Start || piece.End > range.End))) continue;

                yield return (run, from, to);
            }
    }

    /// <summary>
    /// The runs <paramref name="ranges"/> reach into, each set as <paramref name="changes"/> says for it: a run reached in part cut where the
    /// ranges start and end in it, the part inside set and the parts outside as they were.
    /// </summary>
    internal static ContentChange? RunsSet(EditState state, ContentPart root, IReadOnlyList<EditRange> ranges, Func<ContentPart, IReadOnlyDictionary<string, string?>> changes)
    {
        var writes = new List<ContentWrite>();

        // Each run once: the stretch of it reached, from the first piece reached to the last.
        var reached = new Dictionary<ContentPart, (int From, int To)>(ReferenceEqualityComparer.Instance);
        var order = new List<ContentPart>();
        foreach (var (run, from, to) in Runs(root, ranges))
        {
            if (reached.TryGetValue(run, out var was)) reached[run] = (Math.Min(was.From, from), Math.Max(was.To, to));
            else
            {
                reached[run] = (from, to);
                order.Add(run);
            }
        }

        foreach (var run in order)
        {
            var (from, to) = reached[run];
            var prefix = DocxSpelling.Prefix(run);
            var properties = run.Children.FirstOrDefault(part => part.Node is DocxElement { Local: "rPr" });
            var was = properties?.Print() ?? string.Empty;
            var now = DocxSpelling.Properties(properties, "rPr", prefix, DocxSpelling.RunOrder, changes(run)) ?? string.Empty;

            var (first, last) = Extent(root, run);
            var startsAtStart = from <= first;
            var endsAtEnd = to >= last;

            if (startsAtStart)
            {
                // The run's own properties are the reached part's: set in place, and the rest after it cut off as it was.
                writes.Add(properties is not null
                    ? new ContentWrite(properties.Start, properties.Length, now)
                    : new ContentWrite(StartTag(run).End, 0, now));
                if (!endsAtEnd) writes.AddRange(Cut(run, to, was, prefix));
            }
            else
            {
                writes.AddRange(Cut(run, from, now, prefix));
                if (!endsAtEnd) writes.AddRange(Cut(run, to, was, prefix));
            }
        }

        if (writes.Count == 0) return null;

        // A run's words cut at both ends are told to keep their spaces once.
        var ordered = writes.DistinctBy(write => (write.Start, write.Length, write.Text)).OrderBy(write => write.Start).ToList();
        if (Overlapping(ordered)) return null;

        var change = new ContentChange(ordered, 0);
        if (!state.HasSelection) return change with { Caret = change.Carried(state.Caret) };

        var picked = ranges.OrderBy(range => range.Start)
            .Select(range => (Start: change.Carried(range.Start, leansAfter: true), End: change.Carried(range.End)))
            .Select(range => new EditRange(range.Start, Math.Max(0, range.End - range.Start)))
            .ToList();
        return change with { Caret = picked[^1].End, PicksOut = picked };
    }

    /// <summary>
    /// Where what <paramref name="run"/> draws starts and ends: its first letter, tab or picture and its last — so what is picked out from the
    /// first to the last is the whole run, set in place, and never cut off from tags with nothing between them. Between its properties and its
    /// closing tag, for a run that draws nothing.
    /// </summary>
    private static (int First, int Last) Extent(ContentPart root, ContentPart run)
    {
        int? first = null, last = null;
        foreach (var piece in DocxDrawn.Within(root, run.Start, run.End))
        {
            if (!ReferenceEquals(piece.Run, run) || piece.Kind is DocxPieceKind.End or DocxPieceKind.Stop) continue;

            first = Math.Min(first ?? piece.Start, piece.Start);
            last = Math.Max(last ?? piece.End, piece.End);
        }

        if (first is { } drawnFirst && last is { } drawnLast) return (drawnFirst, drawnLast);

        var start = run.Children.FirstOrDefault(part => part.Node is DocxElement { Local: "rPr" })?.End ?? StartTag(run).End;
        var close = run.Children.LastOrDefault(part => part.Role == Roles.Close);
        return (start, close?.Start ?? run.End);
    }

    private static ContentPart StartTag(ContentPart element) => element.Children.First(part => part.Kind == DocxKinds.Tag);

    /// <summary>
    /// What cuts <paramref name="run"/> at <paramref name="at"/>: the run ended there and another begun, set as <paramref name="properties"/> —
    /// inside its words, those ended and begun again keeping their spaces, and the words before keeping theirs too.
    /// </summary>
    private static IEnumerable<ContentWrite> Cut(ContentPart run, int at, string properties, string prefix)
    {
        var t = run.Children.FirstOrDefault(part => part.Node is DocxElement { Local: "t" } && part.Start < at && at < part.End);
        if (t is null)
        {
            yield return new ContentWrite(at, 0, $"</{prefix}:r><{prefix}:r>{properties}");
            yield break;
        }

        if (Unpreserved(t) is { } tag) yield return new ContentWrite(tag.Start, tag.Length, Preserving(tag.Node.Text));
        yield return new ContentWrite(at, 0, $"</{prefix}:t></{prefix}:r><{prefix}:r>{properties}<{prefix}:t xml:space=\"preserve\">");
    }

    /// <summary>
    /// The paragraphs <paramref name="ranges"/> — or the caret, where nothing is picked out — stand in, each set as <paramref name="changes"/>
    /// says for its properties.
    /// </summary>
    internal static ContentChange? ParagraphsSet(EditState state, ContentPart root, Func<ContentPart, IReadOnlyDictionary<string, string?>> changes)
    {
        var (from, to) = state.HasSelection ? (state.Selection.Min(range => range.Start), state.Selection.Max(range => range.End)) : (state.Caret, state.Caret);
        var writes = new List<ContentWrite>();
        foreach (var paragraph in DocxDrawn.Paragraphs(root, from, to))
        {
            if (paragraph.Children.Count(part => !part.Derived) == 1) continue;

            var prefix = DocxSpelling.Prefix(paragraph);
            var properties = paragraph.Children.FirstOrDefault(part => part.Node is DocxElement { Space: DocxSpaces.W, Local: "pPr" });
            var now = DocxSpelling.Properties(properties, "pPr", prefix, DocxSpelling.ParagraphOrder, changes(paragraph)) ?? string.Empty;

            writes.Add(properties is not null ? new ContentWrite(properties.Start, properties.Length, now) : new ContentWrite(StartTag(paragraph).End, 0, now));
        }

        if (writes.Count == 0) return null;

        var change = new ContentChange([.. writes.OrderBy(write => write.Start)], 0);
        if (!state.HasSelection) return change with { Caret = change.Carried(state.Caret) };

        var picked = state.Selection.OrderBy(range => range.Start)
            .Select(range => (Start: change.Carried(range.Start, leansAfter: true), End: change.Carried(range.End)))
            .Select(range => new EditRange(range.Start, Math.Max(0, range.End - range.Start)))
            .ToList();
        return change with { Caret = picked[^1].End, PicksOut = picked };
    }
}
