using System;
using System.Collections.Generic;
using System.Linq;

namespace Nexaflow.Markdown.Editing;

/// <summary>
/// A stretch of source the reader is being shown literally rather than typeset — a command being typed,
/// or one that backspace has just un-rendered.
/// </summary>
/// <param name="Start">Offset of the first raw character.</param>
/// <param name="End">One past the last.</param>
public readonly record struct RawZone(int Start, int End)
{
    /// <summary>How many characters are raw.</summary>
    public int Length => End - Start;


    /// <summary>Whether the caret at <paramref name="offset"/> is inside or at either edge of the zone.</summary>
    public bool Holds(int offset) => offset >= Start && offset <= End;
}

/// <summary>One selected stretch of source.</summary>
/// <param name="Start">Offset of the first selected character.</param>
/// <param name="Length">How many characters.</param>
public readonly record struct EditRange(int Start, int Length)
{
    /// <summary>One past the last selected character.</summary>
    public int End => Start + Length;
}

/// <summary>
/// Where a reader stands in some content, as a value: where the caret is, what is picked out, and which part (if any) is being shown as
/// written. Never what is written — that is the source's, held by its parser (<see cref="ITranspile"/>) — so nothing that holds a state
/// can read the source through it, and a bound on where a caret may stand is asked of the source, or of what was read, where it matters.
///
/// <para>
/// <strong>Every edit here is one change to the source</strong> (<see cref="ContentChange"/>): typing over a selection, wrapping three
/// cells, taking out a symbol — handed to the source's parser to write, which refuses one that reaches past what is written. So what keeps
/// edits so they can be taken back, or tells whoever shows the content what changed, reads the change rather than comparing what was
/// written before with what is after.
/// </para>
/// </summary>
/// <param name="Caret">Where the caret sits, as an offset into the source.</param>
/// <param name="Selected">
/// The selected stretches, or nothing. More than one is ordinary rather than exotic: a column of a matrix
/// is three cells that are nowhere near each other in the source.
/// </param>
/// <param name="Raw">The stretch being shown literally, if any.</param>
public sealed record EditState(
    int Caret,
    IReadOnlyList<EditRange>? Selected = null,
    RawZone? Raw = null)
{
    /// <summary>
    /// What is selected: in order, never overlapping, never empty-length. A pass-through, not computed here:
    /// a record's <c>with</c> copies backing fields without re-running property initialisers, so anything
    /// tidied here would go stale the moment a copy set the ranges. <see cref="Select(IReadOnlyList{EditRange})"/>
    /// is the one door in, and it tidies.
    /// </summary>
    public IReadOnlyList<EditRange> Selection => Selected ?? [];

    /// <summary>Whether anything is selected.</summary>
    public bool HasSelection => Selection.Count > 0;

    /// <summary>Where the selection starts.</summary>
    public int SelectionStart => HasSelection ? Selection[0].Start : 0;

    /// <summary>
    /// How far the selection reaches, from its first character to its last. For one stretch that is its
    /// length; for several it spans the gaps between them too, which is why washing and editing go by
    /// <see cref="Selection"/> and not by this.
    /// </summary>
    public int SelectionLength => HasSelection ? Selection[^1].End - Selection[0].Start : 0;

    // There is deliberately no "committed source" here, and no mapping to and from it. The raw stretch
    // used to be cut out, the rest typeset, and the characters painted back over the gap — which meant
    // every offset existed twice and had to be translated at each of two dozen call sites, and the
    // painting covered whatever followed it. The typesetter is told which stretch to set as written
    // instead, so there is one formula, laid out around it, in one set of offsets: the source's.

    // ── Moving and selecting ────────────────────────────────────────────────

    /// <summary>Puts the caret somewhere and drops the selection.</summary>
    public EditState MoveCaretTo(int offset) =>
        this with { Caret = Math.Max(0, offset), Selected = [] };

    /// <summary>Selects one range and leaves the caret at its end.</summary>
    public EditState Select(int start, int length) =>
        length <= 0 ? this with { Selected = [] } : Select([new EditRange(start, length)]);

    /// <summary>Selects several stretches at once, and leaves the caret after the last of them.</summary>
    public EditState Select(IReadOnlyList<EditRange> ranges)
    {
        var tidied = Tidy(ranges);
        return tidied.Count == 0
            ? this with { Selected = [] }
            : this with { Selected = tidied, Caret = tidied[^1].End };
    }

    // ── Writing ─────────────────────────────────────────────────────────────

    /// <summary>
    /// What <paramref name="change"/>, writing nothing, makes of this: the caret where it says and whatever it says is shown as written, and
    /// what is picked out kept while the caret stays where it was. What the change picks out whole (<see cref="ContentChange.Chooses"/>) is
    /// picked out. A change that writes is the source's parser's to write (<see cref="ITranspile"/>), and what it leaves the engine's to say.
    /// </summary>
    public EditState Placing(ContentChange change)
    {
        var caret = Math.Max(0, change.Caret);
        return this with { Caret = caret, Raw = change.Raw, Selected = change.Chooses ?? change.PicksOut ?? (caret == Caret ? Selected : []) };
    }

    // ── Typing ──────────────────────────────────────────────────────────────

    /// <summary>
    /// The change typing one character makes: it replaces whatever is selected and lands at the caret. Content with its own typing rule
    /// gets first refusal before this — its edit handler, asked by the engine (<see cref="IOnEdit"/>). LaTeX's own rule (a backslash opens
    /// a raw stretch, letters extend it) lives with LaTeX, not here, which is what makes <c>\alpha</c> show as itself while being typed
    /// instead of flickering through four failed parses.
    /// </summary>
    public ContentChange Typing(char character) => Writing(character.ToString());

    /// <summary>
    /// The change writing text at the caret makes, replacing whatever is selected, and optionally showing a stretch of the result as
    /// itself rather than as what it means. The one door a content's own typing rule needs, since everything else about typing — what a
    /// selection is, what replacing it means, where the caret lands — is the same question whatever is being written.
    /// </summary>
    public ContentChange Writing(string text, RawZone? shown = null)
    {
        // Over a block of columns, on every line of it.
        if (Selected is ColumnRanges block) return ColumnSelection.Written(this, block, text).Change;
        if (HasSelection) return Written(OverSelection(text), SelectionStart + text.Length, shown);

        var at = Caret;
        return Written([new ContentWrite(at, 0, text)], at + text.Length, shown ?? Shift(Raw, Caret, text.Length));
    }

    /// <summary>Stops showing anything as itself, leaving the source exactly as it stands.</summary>
    public EditState Settled() => Raw is null ? this : this with { Raw = null };

    /// <summary>
    /// The change inserting text at the caret makes, replacing any selection — how a palette key types itself. <paramref name="caretBack"/>
    /// walks the caret back into the hole a template left, so <c>\frac{}{}</c> lands you in the numerator rather than past the whole thing.
    /// A deliberate insertion settles whatever was half-typed.
    /// </summary>
    public ContentChange Inserting(string text, int caretBack = 0)
    {
        if (string.IsNullOrEmpty(text)) return ContentChange.Stay(this);

        var at = HasSelection ? SelectionStart : Caret;
        var writes = HasSelection ? OverSelection(text) : [new ContentWrite(at, 0, text)];

        return Written(writes, at + text.Length - Math.Max(0, caretBack), null);
    }

    /// <summary>
    /// The change wrapping the selection makes, or inserting the pair around the caret — <c>\sqrt{…}</c> over what you picked.
    /// </summary>
    public ContentChange Wrapping(string before, string after)
    {
        // Nothing picked out, so the construct arrives with its arguments empty and the caret in the
        // first of them. The braces are all it takes: the parser makes a hole out of an empty argument
        // and the hole draws itself, so the construct is visible and aimable the moment it arrives
        // without a character of it being written that the reader did not ask for.
        if (!HasSelection) return Inserting(before + after, after.Length);

        // Each stretch keeps its place and gets a wrapper of its own. Gathering them into one wrapper instead would lift a matrix
        // column out of its matrix; wrapping each is what "put a root over what I picked" has to mean when what you picked is
        // three cells.
        var writes = Selection.SelectMany(range => (ContentWrite[])[new(range.Start, 0, before), new(range.End, 0, after)]).ToList();

        // The caret lands inside the last wrapper, as it does when there is only one: everything before it
        // has gained a pair of wrappers, and its own opener sits in front of it.
        var caret = Selection[^1].End
                    + (Selection.Count - 1) * (before.Length + after.Length)
                    + before.Length;

        return Written(writes, caret, null);
    }

    // ── Deleting ────────────────────────────────────────────────────────────

    /// <summary>
    /// The change backspace makes. Behind a rendered command it un-renders rather than deletes: the caret sits after an <c>α</c> that six
    /// characters of source produced, and removing one of those six would leave a broken <c>\alph</c> the reader never asked for. Showing
    /// <c>\alpha</c> raw puts them back in front of what they actually wrote, and a second backspace then deletes a character of it.
    /// </summary>
    /// <param name="renderedBefore">
    /// The construct drawn immediately before the caret, when more than one character produced it. The
    /// caller reads this off the layout; null means there is nothing to un-render.
    /// </param>
    public ContentChange ErasingBack((int Start, int Length)? renderedBefore = null)
    {
        if (Selected is ColumnRanges block) return ColumnSelection.Erased(this, block, forward: false)?.Change ?? ContentChange.Stay(this);
        if (HasSelection) return DeleteSelection();
        if (Caret <= 0) return ContentChange.Stay(this);

        // Inside a raw zone the source is already on show, so backspace just deletes.
        if (Raw is { } zone && zone.Holds(Caret) && Caret > zone.Start)
        {
            var shrunk = zone with { End = zone.End - 1 };
            return DeleteBack(shrunk.Length > 0 ? shrunk : null);
        }

        if (renderedBefore is { } atom && atom.Length > 1 && atom.Start + atom.Length == Caret)
            return new ContentChange([], Caret, new RawZone(atom.Start, atom.Start + atom.Length));

        return DeleteBack(Raw);
    }

    /// <summary>
    /// The change taking out one stretch of the source makes, leaving the caret where it began — how a whole symbol goes when backspace lands
    /// behind one. Six characters of <c>\alpha</c> are one α to look at and one thing to delete. A stretch reaching past what is written is the
    /// source's to refuse.
    /// </summary>
    public ContentChange Removing(int start, int length)
    {
        var from = Math.Max(0, start);
        if (length <= 0) return ContentChange.Stay(this);

        return Written([new ContentWrite(from, length, string.Empty)], from, null);
    }

    /// <summary>
    /// The change forward delete makes. Never un-renders — you cannot be looking at what is ahead of the caret. At the end of what is written
    /// there is nothing to take, which the source says by refusing it.
    /// </summary>
    public ContentChange ErasingForward()
    {
        if (Selected is ColumnRanges block) return ColumnSelection.Erased(this, block, forward: true)?.Change ?? ContentChange.Stay(this);
        if (HasSelection) return DeleteSelection();

        return Written([new ContentWrite(Caret, 1, string.Empty)], Caret, Shift(Raw, Caret, -1));
    }

    // ── Mechanics ───────────────────────────────────────────────────────────

    /// <summary>Cuts out everything selected, as one change.</summary>
    private ContentChange DeleteSelection() => Written(OverSelection(string.Empty), SelectionStart, null);

    /// <summary>
    /// The writes that put <paramref name="text"/> where what is selected stands: the first stretch written over with it, and every
    /// other stretch taken out — one change, however far apart the stretches are.
    /// </summary>
    private ContentWrite[] OverSelection(string text) =>
        [.. Selection.Select((range, at) => new ContentWrite(range.Start, range.Length, at == 0 ? text : string.Empty))];

    /// <summary>
    /// <paramref name="writes"/> made to the document as one change, with the caret at <paramref name="caret"/> in what they come to,
    /// nothing picked out, and <paramref name="raw"/> shown as written.
    /// </summary>
    private static ContentChange Written(IReadOnlyList<ContentWrite> writes, int caret, RawZone? raw) => new(writes, Math.Max(0, caret), raw);

    /// <summary>
    /// Ranges in order, none before the start, with empties dropped and overlaps merged — so nothing downstream has to wonder whether a
    /// selection can contradict itself. One reaching past what is written is the source's to bound, where it is read.
    /// </summary>
    private static IReadOnlyList<EditRange> Tidy(IReadOnlyList<EditRange>? ranges)
    {
        if (ranges is null || ranges.Count == 0) return [];

        var clipped = ranges
            .Select(r => (Start: Math.Max(r.Start, 0), End: Math.Max(r.End, 0)))
            .Where(r => r.End > r.Start)
            .OrderBy(r => r.Start)
            .ToList();
        if (clipped.Count == 0) return [];

        var merged = new List<EditRange>();
        var (start, end) = clipped[0];
        foreach (var (nextStart, nextEnd) in clipped.Skip(1))
        {
            if (nextStart <= end) { end = Math.Max(end, nextEnd); continue; }
            merged.Add(new EditRange(start, end - start));
            (start, end) = (nextStart, nextEnd);
        }

        merged.Add(new EditRange(start, end - start));
        return merged;
    }

    /// <summary>The character before the caret taken out, with <paramref name="raw"/> shown as written afterwards.</summary>
    private ContentChange DeleteBack(RawZone? raw) =>
        Written([new ContentWrite(Caret - 1, 1, string.Empty)], Caret - 1, raw);

    /// <summary>Keeps a raw zone over the same characters after an edit somewhere else moved them.</summary>
    private static RawZone? Shift(RawZone? zone, int at, int by)
    {
        if (zone is not { } z) return null;
        if (at <= z.Start) return z with { Start = z.Start + by, End = z.End + by };
        return at < z.End ? z with { End = z.End + by } : z;
    }
}
