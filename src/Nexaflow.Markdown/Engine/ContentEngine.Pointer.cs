using System;
using System.Collections.Generic;
using System.Linq;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Prose;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Engine.Prose;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Markdown.Layout.Lines;

namespace Nexaflow.Markdown.Engine;

/// <summary>
/// Presses: where one lands, what it means there, and what a drag after it chooses or carries.
///
/// <para>
/// <strong>A press means what the piece it lands on says it means, before it means a place.</strong> A piece that answers to
/// a gesture (<see cref="LayoutActions"/>) is asked first: a box ticked is written, a link into the content is followed here,
/// and anything else is the host's (<see cref="Answered"/>). Only a press nothing answers puts the caret down or picks
/// something out — and which of those is decided by whether it landed squarely on a thing or at a stop beside it.
/// </para>
/// </summary>
public sealed partial class ContentEngine
{
    private LayoutPiece _anchorNode;
    private LayoutPoint _pressedAt;
    private bool _dragging;

    /// <summary>Where a block of columns being dragged out was begun — its line and column — or null where none is.</summary>
    private (int Row, int Column)? _column;

    private bool _moving;
    private int _dropAt;

    /// <summary>The piece what is carried is over, which the language it is written in is told where it is let go.</summary>
    private LayoutPiece _dropOver;

    /// <summary>Where the pointer is while something is carried, which the language it is let go in is told too.</summary>
    private LayoutPoint _dropPoint;

    /// <summary>
    /// A carry of a language's own, picked up by the press that began it (<see cref="IOnMove.Lift"/>) — or null, where what is carried
    /// is what is picked out.
    /// </summary>
    private ContentCarry? _carry;

    /// <summary>
    /// The reading a carry of a language's own was picked up in, which is the only content it can be let go in — the same reading
    /// through every laying out of it while the carry is under way (<see cref="ReadingOf"/>).
    /// </summary>
    private object? _carriedIn;
    private Laid? _preview;
    private Moved? _previewOf;
    private (int Start, int End) _previewMoved;

    /// <summary>Where on the page what a carry would go into stands, where its language marks that rather than showing the result (<see cref="IOnMove.DropTarget"/>).</summary>
    private LayoutRect? _marked;

    /// <summary>How near a stop a press has to be to mean the stop rather than the thing, in layout pixels.</summary>
    private const double CaretReach = 3.0;

    /// <summary>What answers what the pieces of the content mean by a gesture — the host — or null where nothing does.</summary>
    private ILayoutActions? _answers;

    /// <summary>Whether the host answered the gesture, which is the end of it.</summary>
    internal bool Answered(LayoutAct act) => _answers?.Invoke(act) == true;

    /// <summary>What the host offers where a gesture landed, beside what the content itself offers.</summary>
    internal IReadOnlyList<LayoutIntent> Hosted(LayoutAct act) => _answers?.Menu(act) ?? [];

    /// <summary>Brings <paramref name="at"/> onto the page: whatever shows the content scrolls to it, and the page is not held still meanwhile.</summary>
    private void Reveal(LayoutRect at)
    {
        View.Moving = true;
        Tell(new ContentChanges(ContentChanged.Revealed) { Bring = at });
        BringOnto(at);
    }

    /// <summary>The content as it would read if what is being carried were let go where it is now, with what is carried, or null.</summary>
    internal (Laid Laid, int Start, int End)? Preview => _preview is { } preview ? (preview, _previewMoved.Start, _previewMoved.End) : null;

    /// <summary>Where what is being carried would land, or null where nothing is — or where what it would go into is marked out instead (<see cref="Marking"/>).</summary>
    internal int? Dropping => _moving && _marked is null ? _dropAt : null;

    /// <summary>Where on the page what is being carried would go into stands, where its language marks that out rather than showing the result — or null.</summary>
    internal LayoutRect? Marking => _moving ? _marked : null;

    /// <summary>What a press, a drag or a release comes to.</summary>
    private bool Pointed(ContentInput input)
    {
        switch (input)
        {
            case ContentPress { Clicks: >= 2 } twice:
                Twice(twice.At);
                return true;

            case ContentPress press:
                return Press(press.At, press.Modifiers);

            case ContentDrag drag:
                Drag(drag.At);
                return true;

            case ContentRelease:
            Release();
            return true;

            case ContentHover hover:
                Hover(hover.At);
                PointerOver(hover.At);
                return true;

            case ContentSlide slide:
                return Slide(slide.At, slide.By);

            default:
                return false;
        }
    }

    /// <summary>What the pointer over the content shows now (<see cref="ContentChanged.Pointer"/>).</summary>
    public ContentPointer Pointer => _pointerShows;

    private ContentPointer _pointerShows = new(PointerShape.Arrow, null);

    /// <summary>Whether the pointer is on the buttons in the corner of the block it is over, which are drawn faint until it is.</summary>
    internal bool PointerOnCorner { get; private set; }

    /// <summary>
    /// The pointer at <paramref name="at"/>, or off the content where that is null: asked once of what is there, and told only where it comes to
    /// something else — another shape or another tip (<see cref="ContentChanged.Pointer"/>), or onto or off the corner's buttons, which is drawn
    /// again — so a pointer moving over the one piece costs nothing told and nothing painted.
    /// </summary>
    private void PointerOver(LayoutPoint? at)
    {
        var (shows, onCorner) = at is { } where ? (PointerAt(where), OnCorner(where)) : (new ContentPointer(PointerShape.Arrow, null), false);

        if (onCorner != PointerOnCorner)
        {
            PointerOnCorner = onCorner;
            Tell(ContentChanged.Drawn);
        }

        if (shows == _pointerShows) return;

        _pointerShows = shows;
        Tell(new ContentChanges(ContentChanged.Pointer) { Pointer = shows });
    }

    /// <summary>
    /// What the pointer at <paramref name="at"/> shows: a hand over a piece that answers to a press, saying what it leads to; otherwise what is
    /// there says (<see cref="PointedAt"/>).
    /// </summary>
    private ContentPointer PointerAt(LayoutPoint at)
    {
        if (Offered(at, LayoutGesture.Click) is { } act) return new ContentPointer(PointerShape.Hand, act.Intent.Tip ?? act.Intent.Target);

        var (shape, tip) = PointedAt(at);
        return new ContentPointer(shape, tip);
    }

    // ── A press ─────────────────────────────────────────────────────────────

    /// <summary>
    /// A press, taken as what it means where it landed. True where the content took it; false is a press that landed on
    /// nothing of the content, which whatever shows it may want for itself.
    /// </summary>
    private bool Press(LayoutPoint at, HeldKeys modifiers)
    {
        _pressedAt = at;
        _caretSeen = at.Y;
        _moving = false;
        _carry = null;

        // A box's bar is the box's to slide, and no place in what it holds.
        if (modifiers == HeldKeys.None && PressedBar(at)) return true;

        // A piece that answers to a press means what it answers with, and not a place to put the caret. Only a plain press:
        // Ctrl and Shift are adding to a selection, which is not what a press on a node means.
        if (modifiers == HeldKeys.None && Offered(at, LayoutGesture.Click) is { } act && Meant(act)) return true;

        // Alt and a press begins a block of columns, in content laid line by line, which a drag stretches.
        _column = null;
        if (modifiers.HasFlag(HeldKeys.Alt) && this.Lined)
        {
            _dragging = true;
            _column = this.PlaceAt(at);
            Apply(this.ColumnsBetween(_column.Value, _column.Value), notify: false);
            return true;
        }

        // Several things chosen at once: what Ctrl presses is added to what is chosen, or taken back out of it.
        if (modifiers.HasFlag(HeldKeys.Control))
        {
            _dragging = false;
            Toggle(at);
            return true;
        }

        // From where the choosing started to the press, as a drag from there would choose — from the caret, where nothing is
        // chosen yet — and a drag after it goes on choosing from the same place.
        if (modifiers.HasFlag(HeldKeys.Shift))
        {
            if (!this.State.HasSelection)
            {
                Anchor = this.State.Caret;
                _anchorNode = _laid.Root.WordsAt(Anchor);
            }

            _dragging = true;
            ChooseTo(at);
            return true;
        }

        Anchor = _laid.OffsetAt(at);
        _anchorNode = _laid.PieceAt(at);

        // Content a binding supplied has nowhere to put the caret: a press on it picks out what was pressed, whole. And
        // nowhere to put a selection either, so a press that landed on none of it is not a press on this content at
        // all — the nearest piece still answers for an empty corner of a drawing, and picking that would be picking
        // something the reader never pointed at.
        if (Supplied(_anchorNode))
        {
            if (!_anchorNode.Squarely(at)) return false;

            PickPressed(_anchorNode);
            Picked(at);
            return true;
        }

        _dragging = true;

        // Pressing on what is already selected is how a move begins — the reader is picking the term up, not starting a new
        // selection over it. The selection is kept until the button comes back up, so a press that turns out to be an
        // ordinary click can still fall through to placing the caret.
        //
        // Carrying content is a write, and every other write asks this first. A document only read has nothing to
        // carry: a generated drawing is the case that showed it, where the offsets a move would be spelled against
        // describe no stretch anybody could write, and laying out the drop threw rather than doing nothing.
            //
            // What a press picks up is the language's to say where it is asked (IOnMove.Lift): what is picked out, as above, or a carry
            // of its own that this press alone picks up — the edge of a box — with nothing picked out first.
            if (!Unwritable)
            {
                var (lift, root) = Lifted(_anchorNode, at);

                if (lift is ContentCarry carry)
                {
                    (_carry, _carriedIn, _moving, _dropAt, _dropOver, _dropPoint) = (carry, root, true, Anchor, _anchorNode, at);
                    return true;
                }

                if (Covers(Anchor)) { _moving = true; _dropAt = Anchor; return true; }
            }

            PressedOn(at);
            return true;
        }

        /// <summary>
        /// What a press that picked nothing up means: something pressed squarely is that thing picked out, and a press at a stop is the
        /// caret put down there.
        /// </summary>
        private void PressedOn(LayoutPoint at)
        {
            ClearSelection();

        // A press squarely on something means that thing; a press at a stop — between two things, or at the edge of one —
        // means the place. One rule for every kind of content: a note pressed is a note picked, and a letter pressed at its
        // edge is a caret put down beside it. A run of text is written in rather than picked up, so a press inside one is a
        // caret between two of its letters — including the press that has to show it as written before there is anywhere to
        // put one.
        if (Writing(_anchorNode, at)) return;

        if (On(_anchorNode, at)) { SelectNodes(ContentSelection.Of(_anchorNode)); Picked(at); return; }

        TakeCaret(_laid.Root.OffsetAt(at), _laid.CaretPlaceNear(at));
    }

        /// <summary>
        /// What a press on <paramref name="pressed"/> at <paramref name="at"/> picks up, as the language it landed in answers
        /// (<see cref="IOnMove.Lift"/>), and the content it landed in. What is picked out, where the language is not asked — it has no
        /// <see cref="IOnMove"/> — and where it falls over being asked.
        /// </summary>
        private (ContentLift Lift, object? Reading) Lifted(LayoutPiece pressed, LayoutPoint at)
        {
            var (piece, part, root) = Reached(Landing, pressed);
            if (part is null || ContentLanguages.WrittenIn(root)?.Editing.OnMove is not { } onMove) return (ContentLift.Selection, null);

            try
            {
                return (onMove.Lift(new ContentGrip(Landing, piece, part, root, at)), ReadingOf(root.Node));
            }
            catch
            {
                return (ContentLift.Selection, null);
            }
        }

        /// <summary>The piece the pointer was last over, and what it shows there — asked of the language again only once it is over another.</summary>
        private (LayoutPiece Piece, PointerShape? Pointer) _hovered;

        /// <summary>
        /// What the pointer shows over <paramref name="piece"/> where a press there would pick up a carry of the language's own
        /// (<see cref="ContentCarry.Pointer"/>), and while one is carried — or null for the pointer the place has anyway. The language is
        /// asked only as the pointer arrives on another piece, never as it moves along one.
        /// </summary>
        internal PointerShape? Gripping(LayoutPiece piece, LayoutPoint at)
        {
            if (_moving && _carry is { } carried) return carried.Pointer;
            if (Unwritable) return null;
            if (piece == _hovered.Piece) return _hovered.Pointer;

            _hovered = (piece, Lifted(piece, at).Lift is ContentCarry carry ? carry.Pointer : null);
            return _hovered.Pointer;
        }

    /// <summary>Adds what a press lands on to what is chosen — or, where all of it is chosen already, takes it back out.</summary>
    private void Toggle(LayoutPoint at)
    {
        if (Supplied(_laid.PieceAt(at))) { TogglePicked(_laid.PieceAt(at)); return; }

        var piece = _laid.PieceAt(at).Selectable();
        if (!piece.Exists || piece.Sits() is not { Length: > 0 } sits) return;

        Anchor = sits.Start;
        _anchorNode = piece;

        var pressed = new EditRange(sits.Start, sits.Length);
        var chosen = this.State.Selection;

        IReadOnlyList<EditRange> next = chosen.Any(range => range.Start <= pressed.Start && range.End >= pressed.End)
            ? [.. chosen.SelectMany(range => Outside(range, pressed))]
            : [.. chosen, pressed];

        if (next.Count == 0) { ClearSelection(); return; }

        if (!SelectRanges(next)) return;

        _chosenWhole = this.State.Selection;
        Picked(at);
    }

    /// <summary>What of <paramref name="range"/> lies outside <paramref name="taken"/>.</summary>
    private static IEnumerable<EditRange> Outside(EditRange range, EditRange taken)
    {
        if (taken.End <= range.Start || taken.Start >= range.End)
        {
            yield return range;
            yield break;
        }

        if (taken.Start > range.Start) yield return new EditRange(range.Start, taken.Start - range.Start);
        if (taken.End < range.End) yield return new EditRange(taken.End, range.End - taken.End);
    }

    /// <summary>
    /// Puts the caret inside a run of text that was pressed, and says whether it did. A run showing something worked out (a
    /// rounded value, a percentage) has nowhere to put a caret since what is drawn isn't what was written — pressing it reveals
    /// the source first, then re-answers the press against that.
    /// </summary>
    private bool Writing(LayoutPiece piece, LayoutPoint at)
    {
        if (piece.Words is not { } words || piece.Part is not { } part) return false;

        if (!words.Maps)
        {
            // A run that only says something about its part — the share of a pie a slice takes — is not written in: the press
            // means the slice, which is what the ordinary rules already do with it.
            if (_readOnly || !words.Writes) return false;

            Apply(this.State.MoveCaretTo(part.Start) with { Raw = new RawZone(part.Start, part.End()) }, notify: false);
        }

        TakeCaret(_laid.Root.OffsetAt(_pressedAt));
        return true;
    }

    /// <summary>
    /// Whether a press lands on <paramref name="piece"/> itself rather than at one of its stops. The reach is capped at a
    /// quarter of the piece's width so a letter as narrow as an "i" still has a place at each side.
    /// </summary>
    private static bool On(LayoutPiece piece, LayoutPoint at)
    {
        if (!piece.Exists) return false;

        var box = piece.Ink();
        if (box.IsEmpty || !box.Contains(at)) return false;

        var reach = Math.Min(CaretReach, box.Width / 4);
        return at.X - box.Left > reach && box.Right - at.X > reach;
    }

    // ── A drag, and letting go ──────────────────────────────────────────────

    /// <summary>
    /// The pointer moved while pressed, far enough to be a drag — how far that is being the pointer's to say, since it is
    /// counted in the pixels of the screen.
    /// </summary>
    private void Drag(LayoutPoint at)
    {
        if (DraggedThumb(at) || !_dragging) return;

        if (_column is { } begun)
        {
            Apply(this.ColumnsBetween(begun, this.PlaceAt(at)), notify: false);
            return;
        }

        // Carrying something: the content is shown as it would read if it were let go here, with the carried part marked out,
        // so the reader is choosing between finished results.
        if (_moving)
        {
            // Where it lands is the offset and the piece both: a language that says what a move means decides by the piece
            // (IOnMove), and a piece holding no stop of its own — a box with its words elsewhere — is crossed with the offset
            // standing still. A carry of a language's own is asked at every point, since only the language knows whether one
            // point on a piece means what another does; the content is laid out again only where what it answers changes.
            var drop = _laid.OffsetAt(at);
            var over = _laid.PieceAt(at);
            if (_carry is null && drop == _dropAt && over == _dropOver) return;

            (_dropAt, _dropOver, _dropPoint) = (drop, over, at);
            if (!BuildPreview() && _carry is not null) return;

            Prerendered();
            Tell(ContentChanged.Drawn | ContentChanged.Typed);
            return;
        }

        ChooseTo(at);
    }

    /// <summary>Where <paramref name="at"/> stands as a block of columns counts it: the laid line it is on, and the column, a space wide, it is nearest.</summary>
    private (int Row, int Column) PlaceAt(LayoutPoint at)
    {
        var lines = this.LaidLinesBetween(double.NegativeInfinity, double.PositiveInfinity);
        var row = lines.FindLastIndex(line => line.Top <= at.Y);

        return (Math.Max(row, 0), Math.Max(0, (int)Math.Round(at.X / this.BlockColumnWidth)));
    }

    /// <summary>Where <paramref name="offset"/> stands as a block of columns counts it: the laid line holding it, and its column on the page.</summary>
    private (int Row, int Column) BlockPlaceOf(int offset)
    {
        var lines = this.LaidLinesBetween(double.NegativeInfinity, double.PositiveInfinity);
        var row = lines.FindLastIndex(line => line.Start <= offset);

        return (Math.Max(row, 0), Math.Max(0, (int)Math.Round(_laid.Root.CaretRect(offset).X / this.BlockColumnWidth)));
    }

    /// <summary>How wide a column of a block is: a space, as what is laid line by line sets it.</summary>
    private double BlockColumnWidth
    {
        get
        {
            var characters = LinedSetting.Typed(_style);
            return Math.Max(_medium.Measuring(characters.Face, characters.Size).Of(" ").Advance, 1);
        }
    }

    /// <summary>
    /// <see cref="State"/> with the block from <paramref name="anchor"/> to <paramref name="caret"/> picked out, read off what was laid: on each
    /// laid line between them, from the column it starts at to the column it ends at — as far as a shorter line reaches, with how many spaces would
    /// fill it out to the block — and the caret where it was stretched to.
    /// </summary>
    private EditState ColumnsBetween((int Row, int Column) anchor, (int Row, int Column) caret)
    {
        var lines = this.LaidLinesBetween(double.NegativeInfinity, double.PositiveInfinity);
        if (lines.Count == 0) return this.State;

        anchor = (Math.Clamp(anchor.Row, 0, lines.Count - 1), Math.Max(anchor.Column, 0));
        caret = (Math.Clamp(caret.Row, 0, lines.Count - 1), Math.Max(caret.Column, 0));

        var (first, last) = (Math.Min(anchor.Row, caret.Row), Math.Max(anchor.Row, caret.Row));
        var (low, high) = (Math.Min(anchor.Column, caret.Column), Math.Max(anchor.Column, caret.Column));
        var wide = this.BlockColumnWidth;
        var (ranges, rows, pads) = (new List<EditRange>(), new List<(int, int)>(), new List<int>());

        for (var row = first; row <= last; row++)
        {
            var line = lines[row];
            var middle = line.Top + line.Height / 2;
            // As far right as anything is laid, the line's end: further than that is past the whole of what was laid, which answers its end.
            var end = _laid.OffsetAt(new LayoutPoint(_laid.Width, middle));
            var reached = (int)Math.Round(_laid.Root.CaretRect(end).X / wide);

            var from = reached <= low ? end : _laid.OffsetAt(new LayoutPoint(Math.Min(low * wide, _laid.Width), middle));
            var to = reached <= high ? end : _laid.OffsetAt(new LayoutPoint(Math.Min(high * wide, _laid.Width), middle));

            ranges.Add(new EditRange(from, Math.Max(0, to - from)));
            rows.Add((line.Start, end));
            pads.Add(Math.Max(0, low - reached));
        }

        var block = new ColumnRanges(ranges, rows, pads, anchor, caret, _style.TabWidth);
        return this.State with { Selected = block, Caret = block.CaretOffset, Raw = null };
    }

    /// <summary>Chooses from the anchor to <paramref name="at"/>: what a drag there chooses, and what Shift and a press there choose.</summary>
    private void ChooseTo(LayoutPoint at)
    {
        // From content a binding supplied, there are no characters to choose between: it picks out every piece of it spanned.
        if (Supplied(_anchorNode)) { PickSpanned(at); return; }

        var pointed = _laid.PieceAt(at);
        var offset = _laid.OffsetAt(at);

        // Through one run of text, or through code, it picks out characters, because that is what dragging through text means
        // (CharactersBetween).
        if (CharactersBetween(_anchorNode, pointed))
        {
            ExtendSelectionTo(offset);
            return;
        }

        if (_anchorNode.Selectable() is { Exists: true } from && pointed.Selectable() is { Exists: true } focus)
        {
            // Between two things neither of which is words, what was dragged over is a set of pieces, not a stretch of text. Inside a
            // matrix that is what makes a drag down a column select the column rather than everything written between its top cell
            // and its bottom one. Through whatever owns each end: landing on a bracket means the group it opens or closes, since half
            // a pair is not a smaller selection, it is one that cannot be read.
            if (!ByLetter(_anchorNode) && !ByLetter(pointed))
            {
                SelectNodes(ContentSelection.Between(_laid.Root, from, focus));
                return;
            }

            // From words, a set of pieces only between two cells the builder declared — down a table's column is the column.
            if (ContentSelection.Gridded(_laid.Root, from, focus) is { } block)
            {
                SelectNodes(block);
                return;
            }
        }

        ChooseStretch(pointed, offset);
    }

    /// <summary>
    /// Chooses the source from one end of a drag to the other, where at least one of them is in words. An end in words is the
    /// letter it is at (<see cref="ByLetter"/>) — where the drag was pressed stays where it was pressed, whatever the drag passes
    /// over, a formula between taken whole and the end of a line no edge. An end on anything else takes the whole of the thing it
    /// is on, so a drag reaching into a formula takes the symbol it reached.
    /// </summary>
    private void ChooseStretch(LayoutPiece pointed, int offset)
    {
        var (anchor, focus) = (Reach(_anchorNode, Anchor), Reach(pointed, offset));
        var (from, to) = (Math.Min(anchor.Start, focus.Start), Math.Max(anchor.End, focus.End));

        Select(from, to - from);
    }

    /// <summary>What one end of a drag, on <paramref name="end"/> at <paramref name="offset"/>, reaches: the letter, in words, or else the whole of the thing it is on.</summary>
    private (int Start, int End) Reach(LayoutPiece end, int offset) =>
        !ByLetter(end) && end.Selectable() is { Exists: true } thing && thing.Sits() is var whole ? (whole.Start, whole.End) : (offset, offset);

    /// <summary>Whether <paramref name="piece"/> is words a drag picks out by the letter: drawn as written, in a language chosen by the letter (<see cref="IContentLanguage.ChosenByLetter"/>).</summary>
    private bool ByLetter(LayoutPiece piece) => piece.Words is { Maps: true } && Language(LanguageOf(piece)).Editing.ChosenByLetter;

    /// <summary>
    /// Whether a drag from <paramref name="from"/> to <paramref name="to"/> picks out characters rather than whole pieces: both ends
    /// in runs of words, and either the one run or two runs of one block whose language draws every character written
    /// (<see cref="IContentLanguage.ShowsWhatWasWritten"/>). Code is the case: each token is a run of its own, but any stretch of it
    /// is one a writer could have typed, so there is no construct for it to cut in half, and growing it out to whole pieces would
    /// grow it out to the whole fence. A formula, a score or a diagram draws what its source meant, and half of one of those is
    /// not a smaller selection but one that cannot be read.
    /// </summary>
    private bool CharactersBetween(LayoutPiece from, LayoutPiece to)
    {
        if (from.Words is not { Maps: true } || to.Words is not { Maps: true }) return false;
        if (from == to) return true;

        return HolderOf(from) == HolderOf(to) && Language(LanguageOf(from)).Editing.ShowsWhatWasWritten;
    }

    private void Release()
    {
        _dragging = false;
        _column = null;
        if (ReleasedThumb() || !_moving) return;

        _moving = false;
        var settled = _previewOf;
        var carried = _carry;
        _carry = null;
        ClearPreview();

        // The press never became a drag. Over the selection, an ordinary click on it, which places the caret there and drops the
        // selection, as clicking a selection does everywhere — in content only read too, where the caret is where picking out starts;
        // over a carry of a language's own, whatever the press would have meant had it picked nothing up, where it may be written.
        if (settled is not { } moved)
        {
            if (carried is not null && !_readOnly) PressedOn(_pressedAt);
            else { ClearSelection(); TakeCaret(Anchor); }

            return;
        }

        if (_readOnly) return;

        // Exactly what was on screen a moment ago — settling is letting go of it, not recomputing something the reader has to
        // check. It is the version the move's change made, written by the parser the move was written through, which holds the
        // source from now on — so what is kept to take back is that change. A host that owns what is written may refuse it.
        if (this.Events?.OnBeforeChange(this.State, moved.Change) == false) return;

        _source = moved.Parser;
        Apply(new EditState(moved.Caret), notify: true);
    }

    /// <summary>
    /// Lays the content out as it would read if what is carried were dropped where it is now, and says whether that is other than
    /// what was laid out for the last place — the same answer again is not laid out again.
    /// </summary>
    private bool BuildPreview()
    {
        // What the language it is let go in says a move there is, where it says, and otherwise the characters carried,
        // emptied and put back at the offset they are over — both of them Moving's to work out (IOnMove).
        // The same move as the last place asked — the same change, the caret left in the same place — is the same picture. Asked of
        // the change, never of what it comes to, which would be comparing the whole document at every move of the pointer.
        var carried = Moving(_dropAt);
        if (carried is { } now ? now.Alike(_previewOf) : _previewOf is null) return false;

        _previewOf = carried;
        _previewMoved = carried is { } moved ? (moved.Wrote.Start, moved.Wrote.End) : default;

// Where the language names what it goes into, that is marked out on the content as it stands, and nothing is laid out again.
_marked = carried is null ? null : Target(_dropAt);
_preview = carried is { } laid && _marked is null ? LaidOut(new EditState(laid.Caret), reading: laid.Parser) : null;

        return true;
    }

    private void ClearPreview()
    {
        var had = _preview is not null || _marked is not null;

        _preview = null;
        _marked = null;
        _previewOf = null;
        _previewMoved = default;

        if (had) Prerendered();
    }

    // ── Two presses ─────────────────────────────────────────────────────────

    /// <summary>
    /// Two presses: what the piece under them means by it, and otherwise the thing pressed chosen rather than the whole of what
    /// holds it — inside content, "the word you clicked" is the symbol you clicked.
    /// </summary>
    private void Twice(LayoutPoint at)
    {
        // Two presses on a block show it as it was written, where it can be written in and is not already.
        if (OpenAsWritten(at)) return;

        var pressed = _laid.PieceAt(at);

        // Content a binding supplied is picked out whole however often it is pressed — and, as for one press, only
        // where the press landed squarely on a piece of it rather than merely nearest one.
        if (Supplied(pressed))
        {
            if (!pressed.Squarely(at)) return;

            PickPressed(pressed);
            this.Events?.OnDoubleClick(WhatIsPickedOut());
            return;
        }

        if (Offered(at, LayoutGesture.DoubleClick) is { } act && (Acted(act) || Answered(act))) return;

        var here = _laid.OffsetAt(at);

        var under = _laid.PieceAt(at).Selectable();

        // In a run of text, the word you pressed is a word of it rather than the whole run.
        if (under is { Words: { Maps: true } words, Part: { } part })
        {
            var (first, after) = words.WordAt(words.LettersBefore(here - part.Start));
            var (from, to) = (words.WrittenFrom(first), words.WrittenTo(after));
            Select(part.Start + from, to - from);
        }
        else if (under.Exists && under.Sits() is { Length: > 0 } sits) Select(sits.Start, sits.Length);
        else Select(Math.Max(0, here - 1), 1);

        // Said last, so what the page is told is what was picked out by the two presses rather than what was there
        // before them. Two presses are a thing that happened; the page says what they come to.
        this.Events?.OnDoubleClick(WhatIsPickedOut());
    }

    // ── What a press means ──────────────────────────────────────────────────

    /// <summary>
    /// What the piece under a point means by <paramref name="gesture"/>: the innermost one that means anything by it, or null
    /// where none does. The corner's buttons stand over the content, so they answer first — each for the block it is the corner of.
    /// </summary>
    internal LayoutAct? Offered(LayoutPoint at, LayoutGesture gesture)
    {
        if (_corner is { } corner && _over is { } block && Answering(corner, at, gesture) is var (button, _)
            && _cornerOffers.TryGetValue(button.At, out var offer))
            return new LayoutAct(gesture, offer, button, block, block, [button], at);

        if (Answering(_laid, at, gesture) is not var (found, meant)) return null;

        var part = found.Naming();
        return new LayoutAct(gesture, meant, found, part, part.TreePart(), [found], at);
    }

    /// <summary>The innermost piece of <paramref name="laid"/> under a point that means something by <paramref name="gesture"/>, and what.</summary>
    private static (LayoutPiece Piece, LayoutIntent Intent)? Answering(Laid laid, LayoutPoint at, LayoutGesture gesture)
    {
        (LayoutPiece, LayoutIntent)? found = null;

        // Only what reaches the point is asked: a link under the pointer is in the block it is over, not anywhere in the document.
        foreach (var (piece, where) in LayoutQuery.PlacedNear(laid.Tree.Root, reach => reach.Contains(at)))
            if (where.Contains(at) && piece.Acts?.For(gesture) is { } intent)
                found = (piece, intent);

        return found;
    }

    /// <summary>
    /// What a press on a piece answering to it comes to, and whether it was taken on: what the content answers itself — a box
    /// ticked, a link into it followed — and then whatever the host says.
    /// </summary>
    private bool Meant(LayoutAct act) => Ticked(act) || Anchored(act) || Acted(act) || Answered(act);

    /// <summary>
    /// A press on a task's box: the mark between its brackets written over as the press means — an edit like any other,
    /// through the content's own edit handling, told to whoever follows it.
    /// </summary>
    private bool Ticked(LayoutAct act)
    {
        if (_readOnly || act.Intent.Verb != MarkdownVerbs.Tick) return false;
        if (act.Node is not { } box
            || (box.Part(MarkdownRoles.Done) ?? box.Part(MarkdownRoles.Todo)) is not { Length: 1 } mark) return false;

        WriteOver(mark.Start, mark.Length, act.Intent.Target == "on" ? "x" : " ");

        return true;
    }

    /// <summary>
    /// Goes to the heading a link into the content names.
    ///
    /// <para>
    /// <strong>A link into the content is never the host's.</strong> Nobody else can answer it: the heading is in this content,
    /// laid out here, and a host handed <c>#getting-started</c> has no way to know what that means or where it went. So it is
    /// answered here and not offered onwards — and a name the content has no heading for is still not the host's, because it
    /// is still a link into this content. It does nothing, which is what a reader sees when they follow a link to a section
    /// somebody deleted.
    /// </para>
    /// </summary>
    private bool Anchored(LayoutAct act)
    {
        if (act.Intent is not { Verb: LayoutVerbs.Navigate, Target: { } where }) return false;

        // A language that says where its links within the document lead answers them itself — a PDF's link to one of its pages.
        if (Language(_named).PlaceOf?.Invoke(where, this.EditedDocument.Current) is { } place) return StandOn(place.Start, place.Below) is not null;

        if (!MarkdownAnchors.IsInPage(where, out var anchor)) return false;

        // A long document may not have laid the heading yet; the outline says where it is, and so where to lay.
        if (Sought(_laid, anchor) is { Exists: true } heading) Reveal(heading.Bounds);
        else if (_window is not null && _outline.Named(anchor) is { } named) Uncovering(_outline.StartOf(named.Unit, named.Entry));

        return true;
    }

    /// <summary>A piece was picked by a press at <paramref name="at"/>. It is chosen either way; this is only the telling.</summary>
    private void Picked(LayoutPoint at)
    {
        if (Offered(at, LayoutGesture.Select) is { } act) Answered(act);
    }
}
