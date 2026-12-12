using System.Globalization;
using System.Text;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Odt;
using Nexaflow.Markdown.Odt.Stages;
using Nexaflow.Markdown.Prose;

using static Nexaflow.Markdown.Odt.Stages.OdtNames;

namespace Nexaflow.Markdown.Engine.Odt;

/// <summary>
/// What an edit means in an OpenDocument: the words a reader writes in its paragraphs, spelled as ODF spells them, among tags and styles
/// nobody writes by hand.
///
/// <para>
/// <strong>Only what is drawn is written in.</strong> What is typed goes in where the caret stands, set as the words either side of it are —
/// escaped, a tab as <c>text:tab</c>, a broken line as <c>text:line-break</c>, a space ODF would not draw as one as <c>text:s</c>
/// (<see cref="OdtSpelling"/>). What is taken back is a drawn character, or the end of a paragraph, which joins it to the next where both
/// stand in holders alike; never a table's cell. Every tag is left as written, so the document stays well-formed and keeps its look.
/// </para>
/// <para>
/// <strong>Enter ends the paragraph</strong> — and, in a list, the item — the next going on set as this one was: every span open at the caret
/// closed and opened again after it, with nothing that names one element alone carried across. Ctrl+B and Ctrl+I set what is picked out in
/// a span of an automatic style of the document's own, added where none says just that.
/// </para>
/// </summary>
internal sealed class OdtEdits : IContentLanguage, IOnEdit, IOnMove
{
    public static OdtEdits Instance { get; } = new();

    /// <inheritdoc/>
    public bool ReadsAsDrawn => true;

    /// <inheritdoc/>
    public bool ChosenByLetter => true;

    /// <inheritdoc/>
    public IOnEdit OnEdit => this;

    /// <inheritdoc/>
    public IOnMove OnMove => this;

    /// <summary>A document's paragraphs offer no corner of their own.</summary>
    public BlockCorner Corner(ContentAsk ask) => BlockCorner.None;

    public ClipboardOffers Clipboard(ContentAsk ask) => ClipboardOffers.All;

    /// <inheritdoc/>
    public ContentChange? Edit(ContentEdit edit) => edit.Kind switch
    {
        EditKind.Pasting => Pasted(edit),
        EditKind.Typing or EditKind.Dropping => Written(edit.State, edit.Root, edit.Text),
        EditKind.Settling => Written(edit.State, edit.Root, edit.Text),
        EditKind.Breaking => Written(edit.State, edit.Root, OdtSpelling.LineBreak.ToString()),
        EditKind.Tabbing => Written(edit.State, edit.Root, "\t"),
        EditKind.Erasing => Taken(edit, forward: false),
        EditKind.Deleting => Taken(edit, forward: true),
        EditKind.Emboldening => Set(edit, OdtSetting.Bold),
        EditKind.Emphasising => Set(edit, OdtSetting.Italic),
        _ => null,
    };

    /// <summary>What is picked out, carried as the engine carries a selection.</summary>
    public ContentLift Lift(ContentGrip grip) => ContentLift.Selection;

    /// <summary>What is carried, let go elsewhere: its words written where it was let go, set as the words there are, and taken from where they were.</summary>
    public ContentChange? Move(ContentMove move)
    {
        var state = move.State;
        if (move.Carry is not null || move.Carried.Count == 0) return ContentChange.Stay(state);

        var to = move.To;
        if (move.Carried.Any(range => range.Start < to && to < range.End)) return ContentChange.Stay(state);
        if (OdtDrawn.Writing(move.Root, to) is not { } place) return ContentChange.Stay(state);

        if (Cleared(move.Root, move.Carried, out var words) is not { } taken || words.Length == 0) return ContentChange.Stay(state);
        if (OdtSpelling.Spelled(move.Root, place.At, words) is not { } spelled || Placed(place, spelled, taken) is not { } placed) return ContentChange.Stay(state);

        var change = new ContentChange(Ordered(Worded(move.Root, placed.Writes)), 0);
        var end = placed.Caret(change);

        return change with { Caret = end, PicksOut = [new EditRange(end - spelled.Length, spelled.Length)] };
    }

    // ── Writing ─────────────────────────────────────────────────────────────

    /// <summary>
    /// <paramref name="words"/> written where the caret of <paramref name="state"/> is, or in place of what it picks out — what a key, a paste or
    /// the assistant writes alike. Nothing where the caret stands in no paragraph.
    /// </summary>
    internal static ContentChange Written(EditState state, ContentPart root, string words)
    {
        if (words.Length == 0) return ContentChange.Stay(state);

        var taken = new List<ContentWrite>();
        var at = Math.Clamp(state.Caret, 0, state.Document.Length);

        if (state.HasSelection)
        {
            if (Cleared(root, state.Selection, out _) is not { } cleared) return ContentChange.Stay(state);

            taken = cleared;
            at = FirstTaken(taken, state.Selection.Min(range => range.Start));
        }

        if (OdtDrawn.Writing(root, at) is not { } place || OdtSpelling.Spelled(root, place.At, words) is not { } spelled) return ContentChange.Stay(state);

        // Written before whatever is taken from where it goes, so it lands where the first of that stood.
        if (Placed(place, spelled, taken) is not { } placed) return ContentChange.Stay(state);

        // A space written as text:s only because nothing followed it yet is written as itself once words follow it.
        if (taken.Count == 0 && place.Opens is null && Plainer(root, place.At, words) is { } plain) placed.Writes.Add(plain);

        var change = new ContentChange(Ordered(Worded(root, placed.Writes)), 0);
        return change with { Caret = placed.Caret(change) };
    }

    /// <summary>
    /// Where the first of <paramref name="taken"/> from <paramref name="from"/> on stands — where what replaces a selection goes — passing by what
    /// is taken before it only because of it, as a cell's value; <paramref name="from"/> itself where nothing is.
    /// </summary>
    private static int FirstTaken(List<ContentWrite> taken, int from)
    {
        var first = int.MaxValue;
        foreach (var write in taken)
            if (write.Start >= from && write.Start < first) first = write.Start;

        return first == int.MaxValue ? from : first;
    }

    /// <summary>
    /// <paramref name="text"/> written at <paramref name="place"/> beside <paramref name="taken"/>, as the writes that do it and where the caret
    /// stands after it: in the paragraph one of <paramref name="taken"/> opens there, where one does; in a paragraph written shut at the place,
    /// opened to hold it; else simply there. Null where what is taken writes over the tag such a paragraph is shut with.
    /// </summary>
    private static OdtPlacing? Placed(OdtPlace place, string text, List<ContentWrite> taken)
    {
        var writes = new List<ContentWrite>(taken.Count + 2);

        // A join opened a paragraph written shut where the text goes: the text follows what opened it.
        var opening = taken.FindIndex(write => write.Start == place.At && write.Text.Length > 0);
        if (opening >= 0)
        {
            var opened = taken[opening].Text;
            writes.AddRange(taken);
            writes[opening] = taken[opening] with { Text = opened + text };
            return new OdtPlacing(writes, place.At, opened.Length + text.Length);
        }

        if (place.Opens is { } shut)
        {
            var closer = OdtDrawn.Shut(shut)!;
            if (taken.Exists(write => write.Start < closer.End && closer.Start < write.End)) return null;

            writes.Add(new ContentWrite(closer.Start, closer.Length, ">" + text + OdtDrawn.Closing(shut)));
            writes.AddRange(taken);
            return new OdtPlacing(writes, place.At, 1 + text.Length);
        }

        writes.Add(new ContentWrite(place.At, 0, text));
        writes.AddRange(taken);
        return new OdtPlacing(writes, place.At, text.Length);
    }

    /// <summary>Writes that put text somewhere, and where the caret stands after it: <see cref="Past"/> characters on from where <see cref="Anchor"/> is carried.</summary>
    private readonly record struct OdtPlacing(List<ContentWrite> Writes, int Anchor, int Past)
    {
        public int Caret(ContentChange change) => change.Carried(this.Anchor) + this.Past;
    }

    /// <summary>
    /// Where words go straight after a single <c>text:s</c> that stands after something drawn — a space typed at a paragraph's end, which ODF
    /// would not have drawn written as itself — that space written as a plain one, now words follow it and ODF draws it.
    /// </summary>
    private static ContentWrite? Plainer(ContentPart root, int at, string words)
    {
        if (words.Length == 0 || char.IsWhiteSpace(words[0]) || words[0] == OdtSpelling.LineBreak) return null;
        if (OdtDrawn.Before(root, at) is not { Kind: OdtPieceKind.Whole } space || space.End != at) return null;
        if (space.Part.Node is not OdtElementNode element || !element.Is(Text.S) || element[Text.C] is { } count && count != "1") return null;
        if (OdtDrawn.Paragraph(root, at) is not { } paragraph) return null;

        return OdtSpelling.DrawnBefore(root, space.Start, paragraph) is { } before && !char.IsWhiteSpace(before) && before != OdtSpelling.LineBreak
            ? new ContentWrite(space.Start, space.End - space.Start, " ")
            : null;
    }

    /// <summary>Writes in the order they stand, an insertion before a taking at the same place.</summary>
    private static List<ContentWrite> Ordered(List<ContentWrite> writes) =>
        [.. writes.OrderBy(write => write.Start).ThenBy(write => write.Length)];

    /// <summary>What a table cell holds a value apart from its words by: what kind of value it is, the value in each of its kinds, its currency.</summary>
    private static readonly OdtName[] CellValues = [Office.ValueType, Office.Value, Office.DateValue, Office.TimeValue, Office.BooleanValue, Office.StringValue, Office.Currency];

    /// <summary>
    /// <paramref name="writes"/>, with every table cell they write into that holds a value apart from its words — a number, a date, a string it shows
    /// in place of its paragraphs — made a cell of words: each attribute saying that value written out, so the cell shows what was written in it, as
    /// a word processor shows a cell whose words were written over. An attribute already being written over is left to the write that does it.
    /// </summary>
    private static List<ContentWrite> Worded(ContentPart root, List<ContentWrite> writes)
    {
        var cells = new HashSet<ContentPart>(ReferenceEqualityComparer.Instance);
        var dropped = new List<ContentWrite>();

        foreach (var write in writes)
        {
            if (Cell(root, write.Start) is not { } cell || !cells.Add(cell)) continue;

            foreach (var attribute in Valued(cell))
                if (!writes.Exists(other => other.Start < attribute.End && attribute.Start < other.End))
                    dropped.Add(new ContentWrite(attribute.Start, attribute.Length, string.Empty));
        }

        writes.AddRange(dropped);
        return writes;
    }

    /// <summary>The table cell holding the paragraph at <paramref name="at"/>, the innermost where tables stand in tables — or null where none does.</summary>
    private static ContentPart? Cell(ContentPart root, int at)
    {
        for (var part = OdtDrawn.Paragraph(root, at)?.Parent; part is not null; part = part.Parent)
            if (part.Node is OdtElementNode element && element.Is(Table.TableCell)) return part;

        return null;
    }

    /// <summary>
    /// The attributes of <paramref name="cell"/>'s opening tag that say a value apart from its words, each as written — none where it holds none: a cell
    /// of no type, or of words with no string of its own to show in their place, which is how a word processor writes a cell of words.
    /// </summary>
    private static IEnumerable<ContentPart> Valued(ContentPart cell)
    {
        var element = (OdtElementNode)cell.Node;
        if (element[Office.ValueType] is null or "string" && element[Office.StringValue] is null) yield break;
        if (cell.Children.FirstOrDefault(child => !child.Derived && child.Kind == OdtKinds.Tag && child.Role == Roles.Open) is not { } tag) yield break;

        foreach (var attribute in tag.Children)
        {
            if (attribute.Kind != OdtKinds.Attribute || attribute.Node.Part(Roles.Name)?.Text is not { } written) continue;

            var local = written[(written.IndexOf(':') + 1)..];
            var said = ResolveNames.Read(attribute.Node.Part(Roles.Body));

            // A cell of words keeps saying so; everything saying a value of another kind goes.
            if (local == Office.ValueType.Local && said == "string") continue;

            // Matched by what it names and what it says, so a prefix bound to another namespace saying the same local name is no value of the cell's.
            if (Array.Exists(CellValues, name => name.Local == local && element[name] == said)) yield return attribute;
        }
    }

    /// <summary>
    /// A paste: what was pasted written as it looks, where it came with a look (<see cref="ContentEdit.PastedAsShown"/>) — its blocks as the
    /// document's own paragraphs, headings, lists and tables, its looks as automatic styles added where none says them — or else its words,
    /// as typed.
    /// </summary>
    private static ContentChange Pasted(ContentEdit edit)
    {
        var state = edit.State;

        if (edit.PastedAsShown?.Value is not { Blocks.Count: > 0 } shown) return Written(state, edit.Root, edit.Text);

        var taken = new List<ContentWrite>();
        var at = Math.Clamp(state.Caret, 0, state.Document.Length);

        if (state.HasSelection)
        {
            if (Cleared(edit.Root, state.Selection, out _) is not { } cleared) return ContentChange.Stay(state);

            taken = cleared;
            at = FirstTaken(taken, state.Selection.Min(range => range.Start));
        }

        if (OdtDrawn.Writing(edit.Root, at) is not { } place) return ContentChange.Stay(state);
        if (OdtFragment.Of(edit.Root, place.At, shown) is not { } fragment) return Written(state, edit.Root, edit.Text);
        if (Placed(place, fragment.Words, taken) is not { } placed) return ContentChange.Stay(state);

        placed.Writes.AddRange(fragment.Styles);

        var change = new ContentChange(Ordered(Worded(edit.Root, placed.Writes)), 0);
        return change with { Caret = placed.Caret(change) };
    }

    // ── Taking back ─────────────────────────────────────────────────────────

    /// <summary>
    /// Backspace and Delete: what is picked out, or else the drawn character on that side of the caret — or the end of the paragraph there,
    /// joining the two. Nothing, between a table's cells.
    /// </summary>
    private static ContentChange Taken(ContentEdit edit, bool forward)
    {
        var state = edit.State;
        var root = edit.Root;

        if (state.HasSelection)
        {
            var from = state.Selection.Min(range => range.Start);
            if (Cleared(root, state.Selection, out _) is not { } cleared) return ContentChange.Stay(state);

            // Where clearing opens a paragraph written shut at the selection's start, the caret stands in it, past what opens it.
            var change = new ContentChange(cleared, 0);
            return change with { Caret = change.Carried(from) + cleared.Find(write => write.Start == from && write.Text.Length > 0).Text.Length };
        }

        var caret = Math.Clamp(state.Caret, 0, state.Document.Length);
        var piece = forward ? OdtDrawn.After(root, caret) : OdtDrawn.Before(root, caret);

        if (piece is not { } beside || beside.Kind == OdtPieceKind.Stop) return ContentChange.Stay(state);

        if (beside.Kind == OdtPieceKind.Mark)
        {
            var joined = new ContentChange(Ordered(Worded(root, Joined(beside, closing: null))), 0);

            // Carried from the far side of the join, which lands where the two paragraphs now meet — past the tag one written shut opens with.
            return joined with { Caret = joined.Carried(beside.End, leansAfter: true) };
        }

        List<ContentWrite> writes;

        if (beside.Kind == OdtPieceKind.Letters)
        {
            var at = forward ? Math.Max(caret, beside.Start) : Math.Min(caret, beside.End) - 1;
            var length = 1;

            // A character of two halves goes as one.
            var text = beside.Reads;
            var index = at - beside.Start;
            if (!forward && index > 0 && char.IsLowSurrogate(text[index]) && char.IsHighSurrogate(text[index - 1])) { at--; length = 2; }
            else if (forward && index + 1 < text.Length && char.IsHighSurrogate(text[index]) && char.IsLowSurrogate(text[index + 1])) length = 2;

            writes = [new ContentWrite(at, length, string.Empty)];

            // A space left standing beside another space would draw as one: the second is written as ODF writes a space it draws.
            index = at - beside.Start;
            if (index > 0 && index + length < text.Length && text[index - 1] == ' ' && text[index + length] == ' ')
                writes.Add(new ContentWrite(at + length, 1, OdtSpelling.Space(1)));
        }
        else
        {
            writes = [new ContentWrite(beside.Start, beside.End - beside.Start, string.Empty)];
        }

        return Done(new ContentChange(Ordered(Worded(root, writes)), 0), caret);
    }

    private static ContentChange Done(ContentChange change, int caret) => change with { Caret = change.Carried(caret) };

    /// <summary>
    /// The writes joining the two paragraphs <paramref name="mark"/> stands between, the joined one closing as <paramref name="closing"/> says,
    /// else as the ending one does. A paragraph written shut is joined as the empty paragraph it is: one ending opens where its tag shuts —
    /// unless the join before this one took it whole (<paramref name="continued"/>), when the paragraphs meet past it; one beginning goes whole,
    /// the joined paragraph closing where it stood.
    /// </summary>
    private static List<ContentWrite> Joined(OdtPiece mark, string? closing, bool continued = false)
    {
        var (ending, beginning) = mark.Joins!.Value;
        var kept = closing ?? OdtDrawn.Closing(ending);

        var shut = OdtDrawn.Shut(ending);
        var from = shut is null ? mark.Start : continued ? ending.End : shut.Start;
        var opened = shut is not null && !continued ? ">" : string.Empty;

        if (OdtDrawn.Shut(beginning) is not null) return [new ContentWrite(from, beginning.End - from, opened), new ContentWrite(beginning.End, 0, kept)];

        var writes = new List<ContentWrite> { new(from, mark.End - from, opened) };
        if (OdtDrawn.Tags(beginning).Close is { } close && close.Print() != kept) writes.Add(new ContentWrite(close.Start, close.Length, kept));

        return writes;
    }

    /// <summary>
    /// The drawn characters and the ends of paragraphs within <paramref name="ranges"/>, taken — and what they read as — or null where any is
    /// an end no edit takes. Paragraphs joined one after another close as the first of them.
    /// </summary>
    internal static List<ContentWrite>? Cleared(ContentPart root, IReadOnlyList<EditRange> ranges, out string words)
    {
        var writes = new List<ContentWrite>();
        var read = new StringBuilder();
        words = string.Empty;

        string? chainClosing = null;
        ContentPart? chainEnd = null;
        var renames = new List<int>();
        var dropped = new HashSet<int>();

        foreach (var range in ranges.OrderBy(range => range.Start))
        {
            foreach (var piece in OdtDrawn.Within(root, range.Start, range.End))
            {
                if (piece.Kind == OdtPieceKind.Stop)
                {
                    if (piece.Start >= range.Start && piece.End <= range.End) return null;
                    continue;
                }

                if (piece.Kind == OdtPieceKind.Mark)
                {
                    if (piece.Start < range.Start || piece.End > range.End) continue;

                    var (ending, beginning) = piece.Joins!.Value;

                    // Joining on from the paragraph a join before this one began: the whole run closes as its first.
                    var continued = chainEnd is not null && chainEnd == ending;
                    if (continued)
                    {
                        dropped.UnionWith(renames);
                        renames.Clear();
                    }
                    else
                    {
                        chainClosing = OdtDrawn.Closing(ending);
                    }

                    var joined = Joined(piece, chainClosing, continued);
                    Add(joined[0]);
                    for (var index = 1; index < joined.Count; index++)
                    {
                        writes.Add(joined[index]);
                        renames.Add(writes.Count - 1);
                    }

                    chainEnd = beginning;
                    read.Append('\n');
                    continue;
                }

                var (start, end) = piece.Kind == OdtPieceKind.Letters
                    ? (Math.Max(piece.Start, range.Start), Math.Min(piece.End, range.End))
                    : (piece.Start, piece.End);

                if (end <= start) continue;

                read.Append(piece.Kind == OdtPieceKind.Letters ? piece.Reads.AsSpan(start - piece.Start, end - start) : piece.Reads);
                Add(new ContentWrite(start, end - start, string.Empty));
            }
        }

        words = read.ToString();
        return Ordered(Worded(root, [.. writes.Where((_, index) => !dropped.Contains(index))]));

        void Add(ContentWrite write)
        {
            // Only what takes alone runs together: a join that opens a paragraph written shut writes what opens it.
            var last = write.Text.Length == 0 ? writes.FindLastIndex(each => each.Length > 0 && each.Text.Length == 0) : -1;
            if (last >= 0 && writes[last].End >= write.Start && writes[last].Start <= write.Start)
            {
                writes[last] = new ContentWrite(writes[last].Start, Math.Max(writes[last].End, write.End) - writes[last].Start, string.Empty);
                return;
            }

            writes.Add(write);
        }
    }

    // ── Setting ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Ctrl+B or Ctrl+I: what is picked out — or the word the caret is in — set in a span of the automatic style saying <paramref name="setting"/>,
    /// or unset where all of it already is; each stretch of it in its own span, never across an element's edge. What was picked out stays picked out.
    /// </summary>
    private static ContentChange Set(ContentEdit edit, OdtSetting setting)
    {
        var state = edit.State;
        var root = edit.Root;
        IReadOnlyList<EditRange> ranges;

        if (state.HasSelection) ranges = state.Selection;
        else if (Word(root, state.Caret) is { } around) ranges = [around];
        else return ContentChange.Stay(state);

        var stretches = new List<(int Start, int End, ContentPart? Holder)>();
        var all = true;

        foreach (var range in ranges.OrderBy(range => range.Start))
        {
            foreach (var piece in OdtDrawn.Within(root, range.Start, range.End))
            {
                if (piece.Kind is OdtPieceKind.Mark or OdtPieceKind.Stop) continue;

                var (start, end) = piece.Kind == OdtPieceKind.Letters
                    ? (Math.Max(piece.Start, range.Start), Math.Min(piece.End, range.End))
                    : (piece.Start, piece.End);

                if (end <= start) continue;

                all &= setting.IsSet(LookOf(piece.Part));

                // Pieces side by side in the same element go in one span; a span never crosses an element's edge.
                var holder = piece.Part.Parent;
                if (stretches.Count > 0 && stretches[^1].End == start && stretches[^1].Holder == holder) stretches[^1] = (stretches[^1].Start, end, holder);
                else stretches.Add((start, end, holder));
            }
        }

        if (stretches.Count == 0) return ContentChange.Stay(state);

        if (OdtStyled.Ensure(root, setting, unset: all) is not { } style) return ContentChange.Stay(state);

        var opens = $"<{style.Prefix}:span {style.Prefix}:style-name=\"{OdtSpelling.Attribute(style.Name)}\">";
        var closes = $"</{style.Prefix}:span>";

        var writes = new List<ContentWrite>();
        if (style.Added is { } added) writes.Add(added);
        foreach (var (start, end, _) in stretches)
        {
            writes.Add(new ContentWrite(start, 0, opens));
            writes.Add(new ContentWrite(end, 0, closes));
        }

        var change = new ContentChange(Ordered(writes), 0);

        if (!state.HasSelection)
            return change with { Caret = change.Carried(state.Caret, leansAfter: state.Caret == stretches[0].Start) };

        var picked = ranges.OrderBy(range => range.Start)
            .Select(range => (Start: change.Carried(range.Start, leansAfter: true), End: change.Carried(range.End)))
            .Select(range => new EditRange(range.Start, Math.Max(0, range.End - range.Start)))
            .ToList();

        return change with { Caret = picked[^1].End, PicksOut = picked };
    }

    /// <summary>How the text a part stands in is set: the nearest span's look, else its paragraph's.</summary>
    private static OdtRunLook LookOf(ContentPart part)
    {
        for (var up = part.Parent; up is not null; up = up.Parent)
        {
            if (up.Node is OdtElementNode { Worked: OdtRunLook run }) return run;
            if (up.Node is OdtElementNode { Worked: OdtParagraphLook paragraph }) return paragraph.Run;
        }

        return new OdtRunLook();
    }

    /// <summary>The word the caret stands in — its letters and digits either side of it — or null where it is in none.</summary>
    private static EditRange? Word(ContentPart root, int caret)
    {
        foreach (var piece in OdtDrawn.Within(root, caret, caret))
        {
            if (piece.Kind != OdtPieceKind.Letters || caret < piece.Start || caret > piece.End) continue;

            var start = caret - piece.Start;
            var end = start;
            while (start > 0 && char.IsLetterOrDigit(piece.Reads[start - 1])) start--;
            while (end < piece.Reads.Length && char.IsLetterOrDigit(piece.Reads[end])) end++;

            if (end > start) return new EditRange(piece.Start + start, end - start);
        }

        return null;
    }
}

/// <summary>A setting Ctrl+B or Ctrl+I makes: the text properties saying it and saying it is not, and whether a look already has it.</summary>
internal sealed record OdtSetting(string Called, (string Local, string Value)[] Set, (string Local, string Value)[] Unset, Func<OdtRunLook, bool> IsSet)
{
    public static OdtSetting Bold { get; } = new("Bold",
        [("fo:font-weight", "bold"), ("style:font-weight-asian", "bold"), ("style:font-weight-complex", "bold")],
        [("fo:font-weight", "normal"), ("style:font-weight-asian", "normal"), ("style:font-weight-complex", "normal")],
        look => look.Weight >= 600);

    public static OdtSetting Italic { get; } = new("Italic",
        [("fo:font-style", "italic"), ("style:font-style-asian", "italic"), ("style:font-style-complex", "italic")],
        [("fo:font-style", "normal"), ("style:font-style-asian", "normal"), ("style:font-style-complex", "normal")],
        look => look.Italic);
}
