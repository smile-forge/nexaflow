using System.Collections.Generic;
using System.Linq;
using System.Text;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Prose;
using Nexaflow.Markdown.Rtf;

namespace Nexaflow.Markdown.Engine.Rtf;

/// <summary>
/// What an edit means in an RTF document: the words a reader writes in it, kept among formatting nobody writes by hand.
///
/// <para>
/// <strong>Only what is drawn is written in.</strong> Every character of RTF is either something drawn or the machinery round it —
/// a group's braces, a control word setting a font (<see cref="RtfDrawn"/>). What is typed goes in where the caret stands, set as
/// the words either side of it are, and spelled as RTF spells it (<see cref="RtfSpelling"/>); what is taken back is a drawn
/// character, or the end of a paragraph, which joins it to the next. The machinery stays exactly as it was written, so a group is
/// never left open and nothing the document says that this reader does not draw — its styles, its headers, its notes — changes.
/// </para>
/// <para>
/// <strong>Enter ends the paragraph</strong> (<c>\par</c>), and the next one goes on set as this one was; Shift+Enter breaks the line
/// inside it (<c>\line</c>). Ctrl+B and Ctrl+I set what is picked out strong or emphasised — or, where it already all is, not — in a
/// group of its own, and with nothing picked out, the word the caret is in.
/// </para>
/// <para>
/// <strong>A table stays a table.</strong> An edit that would take the end of a cell or a row is refused, and a paragraph is never
/// ended inside a link's words, which a link holds as one.
/// </para>
/// <para>
/// Every key is answered, because the engine's own answer — the characters themselves, spliced into the source — is RTF only by
/// chance.
/// </para>
/// </summary>
internal sealed class RtfEdits : IContentLanguage, IOnEdit, IOnMove
{
    public static RtfEdits Instance { get; } = new();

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

    /// <inheritdoc/>
    public ContentChange? Edit(ContentEdit edit) => edit.Kind switch
    {
        EditKind.Pasting => Pasted(edit),
        EditKind.Typing or EditKind.Dropping => Written(edit, edit.Text),
        EditKind.Settling when edit.Text == "\n" => Ended(edit),
        EditKind.Settling => Written(edit, edit.Text),
        EditKind.Breaking => Written(edit, RtfSpelling.LineBreak.ToString()),
        EditKind.Tabbing => Written(edit, "\t"),
        EditKind.Erasing => Taken(edit, forward: false),
        EditKind.Deleting => Taken(edit, forward: true),
        EditKind.Emboldening => Set(edit, "b", look => look.Bold),
        EditKind.Emphasising => Set(edit, "i", look => look.Italic),
        _ => null,
    };

    /// <summary>What is picked out, carried as the engine carries a selection.</summary>
    public ContentLift Lift(ContentGrip grip) => ContentLift.Selection;

    /// <summary>
    /// What is carried, let go somewhere else in the document: its words written where it was let go, set as the words there are, and
    /// taken from where they were — the machinery round them staying where it was written.
    /// </summary>
    public ContentChange? Move(ContentMove move)
    {
        var state = move.State;
        if (move.Carry is not null || move.Carried.Count == 0) return ContentChange.Stay(state);

        var to = move.To;
        var whole = Whole(move.Landing, move.Root);
        if (move.Carried.Any(range => range.Start < to && to < range.End)) return ContentChange.Stay(state);

        var root = Covering(move.Root, whole, move.Carried.Min(range => range.Start), Math.Max(to, move.Carried.Max(range => range.End)));
        if (Cleared(root, move.Carried, out var words) is not { } taken || words.Length == 0) return ContentChange.Stay(state);

        // Let go at either edge of what goes, it takes the place of what went.
        var over = taken.FindIndex(write => write.Start == to || write.End == to);
        var at = over >= 0 ? taken[over].Start : to;
        var spelled = RtfSpelling.Spelled(Held(root, at, words), RtfSpelling.Before(root, whole, at));

        if (over >= 0) taken[over] = new ContentWrite(at, taken[over].Length, spelled);
        else taken.Add(new ContentWrite(to, 0, spelled));

        var change = new ContentChange([.. taken.OrderBy(write => write.Start)], 0);
        var end = change.Carried(over >= 0 ? taken[over].End : to, leansAfter: true);

        return change with { Caret = end, PicksOut = [new EditRange(end - spelled.Length, spelled.Length)] };
    }

    // ── Writing ─────────────────────────────────────────────────────────────

    /// <summary>
    /// <paramref name="words"/> written where the caret is, or in place of what is picked out — in the place of its first drawn
    /// character, so they are set as it was.
    /// </summary>
    private static ContentChange Written(ContentEdit edit, string words) => Written(edit.State, edit.Root, Whole(edit.Landing, edit.Root), words);

    /// <summary>
    /// <paramref name="words"/> written where the caret of <paramref name="state"/> is, or in place of what it picks out, read in
    /// <paramref name="root"/>, or in <paramref name="whole"/> where the edit reaches past it — what a key, a paste or the assistant writes alike (<see cref="RtfParagraphUnits"/>).
    /// </summary>
    internal static ContentChange Written(EditState state, ContentPart root, Func<ContentPart> whole, string words)
    {
        if (words.Length == 0) return ContentChange.Stay(state);

        var taken = new List<ContentWrite>();
        int at;

        if (state.HasSelection)
        {
            var covering = Covering(root, whole, state.Selection.Min(range => range.Start), state.Selection.Max(range => range.End));
            if (Cleared(covering, state.Selection, out _) is not { } cleared) return ContentChange.Stay(state);

            taken = cleared;
            at = taken.Count > 0 ? taken[0].Start : state.Selection.Min(range => range.Start);
            words = Held(covering, at, words);
        }
        else
        {
            at = state.Caret;
            words = Held(Covering(root, whole, at, at), at, words);
        }

        var spelled = RtfSpelling.Spelled(words, RtfSpelling.Before(root, whole, at));

        if (taken.Count > 0 && taken[0].Start == at) taken[0] = new ContentWrite(at, taken[0].Length, spelled);
        else taken.Insert(0, new ContentWrite(at, 0, spelled));

        return new ContentChange(taken, at + spelled.Length);
    }

    /// <summary>
    /// A paste: what was pasted written as it looks, where it came with a look (<see cref="ContentEdit.PastedAsShown"/>) — each block a
    /// paragraph's words in a group of its own, the faces and colours it uses added to the document's tables where they are not there yet
    /// (<see cref="RtfWriter.Fragment"/>) — or else its words, as typed. In a link's words it is words: a paragraph or a group there would
    /// break the field the link is.
    /// </summary>
    private static ContentChange Pasted(ContentEdit edit)
    {
        var state = edit.State;
        var whole = Whole(edit.Landing, edit.Root);
        var from = state.HasSelection ? state.Selection.Min(range => range.Start) : state.Caret;

        if (edit.PastedAsShown?.Value is not { Blocks.Count: > 0 } shown || RtfDrawn.Inside(Covering(edit.Root, whole, from, from), from, Kinds.Link))
            return Written(edit, edit.Text);

        var taken = new List<ContentWrite>();
        var at = from;

        if (state.HasSelection)
        {
            var root = Covering(edit.Root, whole, from, state.Selection.Max(range => range.End));
            if (Cleared(root, state.Selection, out _) is not { } cleared) return ContentChange.Stay(state);

            taken = cleared;
            if (taken.Count > 0) at = taken[0].Start;
        }

        var fragment = new RtfWriter().Fragment(shown, RtfHeader.Read(Covering(edit.Root, whole, 0, 0)));

        if (taken.Count > 0 && taken[0].Start == at) taken[0] = new ContentWrite(at, taken[0].Length, fragment.Words);
        else taken.Insert(0, new ContentWrite(at, 0, fragment.Words));

        // What the head names besides goes in before the words: the caret moves on by it, as by them.
        var named = fragment.Named.OrderBy(name => name.At).Select(name => new ContentWrite(name.At, 0, name.Text)).ToList();

        return new ContentChange([.. named, .. taken], at + named.Sum(write => write.Text.Length) + fragment.Words.Length);
    }

    /// <summary>Enter: the paragraph ended where the caret is — except inside a link's words, which a link holds as one.</summary>
    private static ContentChange Ended(ContentEdit edit)
    {
        var state = edit.State;
        var whole = Whole(edit.Landing, edit.Root);
        var at = state.HasSelection ? state.Selection.Min(range => range.Start) : state.Caret;

        return RtfDrawn.Inside(Covering(edit.Root, whole, at, at), at, Kinds.Link) ? ContentChange.Stay(state) : Written(edit, "\n");
    }

    /// <summary>Words as they can be written at <paramref name="at"/>: inside a link, which a paragraph cannot end in, its paragraphs are lines.</summary>
    private static string Held(ContentPart root, int at, string words) =>
        words.Contains('\n') && RtfDrawn.Inside(root, at, Kinds.Link) ? words.Replace('\n', RtfSpelling.LineBreak) : words;

    // ── Taking back ─────────────────────────────────────────────────────────

    /// <summary>
    /// Backspace and Delete: what is picked out, or else the drawn character on that side of the caret — or the end of the paragraph
    /// there, joining the two. Nothing, at the end of a cell or a row.
    /// </summary>
    private static ContentChange Taken(ContentEdit edit, bool forward)
    {
        var state = edit.State;
        var whole = Whole(edit.Landing, edit.Root);

        if (state.HasSelection)
        {
            var from = state.Selection.Min(range => range.Start);
            var root = Covering(edit.Root, whole, from, state.Selection.Max(range => range.End));

            return Cleared(root, state.Selection, out _) is { } cleared ? new ContentChange(cleared, from) : ContentChange.Stay(state);
        }

        var caret = state.Caret;
        var piece = Beside(edit.Root, caret, forward);

        // Past the edge of the stretch of a long document read for this edit, what is next to the caret is in the rest of it.
        if (piece is null && (forward ? edit.Root.End < whole().End : edit.Root.Start > 0))
            piece = Beside(whole(), caret, forward);

        if (piece is not { } beside || beside.Kind == RtfPieceKind.Stop) return ContentChange.Stay(state);

        var write = beside.Kind == RtfPieceKind.Letters
            ? new ContentWrite(forward ? Math.Max(caret, beside.Start) : Math.Min(caret, beside.End) - 1, 1, string.Empty)
            : new ContentWrite(beside.Start, beside.End - beside.Start, string.Empty);

        var change = new ContentChange([write], 0);
        return change with { Caret = change.Carried(caret) };
    }

    private static RtfPiece? Beside(ContentPart root, int caret, bool forward) =>
        forward ? RtfDrawn.After(root, caret) : RtfDrawn.Before(root, caret);

    /// <summary>
    /// The drawn characters and the ends of paragraphs within <paramref name="ranges"/>, taken — and what they read as — or null where
    /// they hold the end of a cell or a row.
    /// </summary>
    internal static List<ContentWrite>? Cleared(ContentPart root, IReadOnlyList<EditRange> ranges, out string words)
    {
        var writes = new List<ContentWrite>();
        var read = new StringBuilder();
        words = string.Empty;

        foreach (var range in ranges.OrderBy(range => range.Start))
        {
            foreach (var piece in RtfDrawn.Within(root, range.Start, range.End))
            {
                if (piece.Kind == RtfPieceKind.Stop) return null;

                var (start, end) = piece.Kind == RtfPieceKind.Letters
                    ? (Math.Max(piece.Start, range.Start), Math.Min(piece.End, range.End))
                    : (piece.Start, piece.End);

                if (end <= start) continue;

                read.Append(piece.Kind == RtfPieceKind.Letters ? piece.Reads.AsSpan(start - piece.Start, end - start) : piece.Reads);

                if (writes.Count > 0 && writes[^1].End >= start)
                    writes[^1] = new ContentWrite(writes[^1].Start, Math.Max(writes[^1].End, end) - writes[^1].Start, string.Empty);
                else
                    writes.Add(new ContentWrite(start, end - start, string.Empty));
            }
        }

        words = read.ToString();
        return writes;
    }

    // ── Setting ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Ctrl+B or Ctrl+I: what is picked out — or the word the caret is in — set by <paramref name="word"/>, each stretch of it in a group of its
    /// own; or unset, where all of it already is (<paramref name="isSet"/>). What was picked out stays picked out.
    /// </summary>
    private static ContentChange Set(ContentEdit edit, string word, Func<TextLook, bool> isSet)
    {
        var state = edit.State;
        var whole = Whole(edit.Landing, edit.Root);
        IReadOnlyList<EditRange> ranges;

        if (state.HasSelection)
        {
            ranges = state.Selection;
        }
        else if (Word(Covering(edit.Root, whole, state.Caret, state.Caret), state.Caret) is { } around)
        {
            ranges = [around];
        }
        else
        {
            return ContentChange.Stay(state);
        }

        var root = Covering(edit.Root, whole, ranges.Min(range => range.Start), ranges.Max(range => range.End));
        var stretches = new List<(int Start, int End)>();
        var all = true;

        foreach (var range in ranges.OrderBy(range => range.Start))
        {
            foreach (var piece in RtfDrawn.Within(root, range.Start, range.End))
            {
                if (piece.Kind is RtfPieceKind.Mark or RtfPieceKind.Stop) continue;

                var (start, end) = piece.Kind == RtfPieceKind.Letters
                    ? (Math.Max(piece.Start, range.Start), Math.Min(piece.End, range.End))
                    : (piece.Start, piece.End);

                if (end <= start) continue;

                all &= isSet(piece.Look);

                // Drawn characters written one after another go in one group; machinery between them would be cut in two by it.
                if (stretches.Count > 0 && stretches[^1].End == start) stretches[^1] = (stretches[^1].Start, end);
                else stretches.Add((start, end));
            }
        }

        if (stretches.Count == 0) return ContentChange.Stay(state);

        var opens = "{\\" + word + (all ? "0 " : " ");
        var change = new ContentChange([.. stretches.SelectMany(stretch => (ContentWrite[])[new(stretch.Start, 0, opens), new(stretch.End, 0, "}")])], 0);

        if (!state.HasSelection)
        {
            var (start, _) = stretches[0];
            return change with { Caret = change.Carried(state.Caret, leansAfter: state.Caret == start) };
        }

        var picked = ranges.OrderBy(range => range.Start)
            .Select(range => (Start: change.Carried(range.Start, leansAfter: true), End: change.Carried(range.End)))
            .Select(range => new EditRange(range.Start, Math.Max(0, range.End - range.Start)))
            .ToList();

        return change with { Caret = picked[^1].End, PicksOut = picked };
    }

    /// <summary>The word the caret stands in — its letters and digits either side of it in the run they are written in — or null where it is in none.</summary>
    private static EditRange? Word(ContentPart root, int caret)
    {
        foreach (var piece in RtfDrawn.Within(root, caret - 1, caret + 1))
        {
            if (piece.Kind != RtfPieceKind.Letters || caret < piece.Start || caret > piece.End) continue;

            var start = caret - piece.Start;
            var end = start;
            while (start > 0 && char.IsLetterOrDigit(piece.Reads[start - 1])) start--;
            while (end < piece.Reads.Length && char.IsLetterOrDigit(piece.Reads[end])) end++;

            if (end > start) return new EditRange(piece.Start + start, end - start);
        }

        return null;
    }

    // ── The tree ────────────────────────────────────────────────────────────

    /// <summary>
    /// The tree an edit from <paramref name="from"/> to <paramref name="to"/> is read in: the one the edit was told about where it holds
    /// both, and otherwise the whole document read again — a long document is read a stretch at a time, and what is picked out can reach
    /// past the stretch the caret is in.
    /// </summary>
    private static ContentPart Covering(ContentPart root, Func<ContentPart> whole, int from, int to) =>
        root.Start <= from && to <= root.End ? root : whole();

    /// <summary>
    /// The whole document's tree, for an edit reaching past <paramref name="root"/> — the stretch of a long document read where it landed — as
    /// the engine hands it over (<see cref="Landing.Whole"/>); <paramref name="root"/> itself, where nothing else is handed over.
    /// </summary>
    private static Func<ContentPart> Whole(Landing landing, ContentPart root) => () => landing.Whole?.Value ?? root;
}
