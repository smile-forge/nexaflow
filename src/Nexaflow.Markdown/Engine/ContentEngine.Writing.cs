using System;
using System.Collections.Generic;
using System.Linq;


using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Localization;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Markdown.Export;

namespace Nexaflow.Markdown.Engine;

/// <summary>
/// The content as it is being written: its source, the caret, what is picked out and what is shown as typed, the layout they
/// were laid to, and every edit made to them.
///
/// <para>
/// <strong>The engine's, because it holds everything an edit needs.</strong> An edit is asked of the language it lands in,
/// which the engine read; it lands on a place in the layout, which the engine laid; and what it comes to is read and laid
/// again, which only the engine does. Whatever shows the content paints what is here and says where the reader is — it keeps
/// none of it.
/// </para>
/// </summary>
public sealed partial class ContentEngine
{
    /// <summary>How wide content is laid out before anything has said how much room it has.</summary>
    private const double UnsaidRoom = 680;

    private string? _named;

    /// <summary>
    /// The name of the language the content is written in — <see cref="ContentLanguages.MarkdownLanguage"/> for a markdown document — as it was
    /// named when the engine was made, or since. Named again, what is shown is read again in it; a null or blank name throws.
    /// </summary>
    public string WrittenIn
    {
        get => _named ?? ContentLanguages.MarkdownLanguage;
        set
        {
            var named = PipelineName(value);
            if (named == _named) return;

            _named = named;
            if (_shownAs is null) return;

            Relaid();
            FreshStart();
        }
    }
    private LayoutStyle _style;

    /// <summary>
    /// What the content is shaped, measured and inked in as it is laid out — the one place the host's medium is named, so laying the content
    /// out turns on nothing but the medium it is handed.
    /// </summary>
    private readonly ILayoutMedium _medium;
    private bool _readOnly;
    private double _laidFor;
    private Laid _laid;

    /// <summary>
    /// What the caret is standing at: one of the layout's places, a place that is not one (<see cref="CaretPlace.Exists"/> false) for a caret
    /// standing somewhere none of them is, or null until something asks (<see cref="At"/>). Kept beside the state because it is about the picture
    /// rather than the text — one offset can be several places — and it is only ever true of the tree it was taken from, so laying out again
    /// forgets it.
    /// </summary>
    private CaretPlace? _at;

    /// <summary>Says the content was laid — what was being looked for found again in it first, so whoever is told reads it as it is.</summary>
    private void Prerendered()
    {
        Refound();
        Tell(ContentChanged.Laid);
    }

    /// <summary>How the content is shown, as whatever shows it last said (<see cref="Show"/>); null until it first says.</summary>
    private ShownAs? _shownAs;

    /// <summary>
    /// Shows the content as <paramref name="shown"/> says, said whole every time by whatever shows it — and works out from what differs what
    /// that comes to. The first time, the document held is taken up as it stands, with the caret where reading starts. Written in another
    /// language, it is read again the same way, with nothing of the last reading to take back or find. Another look, another say in whether
    /// it may be written in, lines wrapped or kept whole, or another word from the host about what it holds lays it again, keeping what is
    /// being written and where. Shown as written or not, the stretch held open changes; and who answers its verbs changes nothing drawn.
    /// </summary>
    public void Show(ShownAs shown)
    {
        var was = _shownAs;
        if (shown == was) return;

        _shownAs = shown;

        _style = shown.Style;
        _readOnly = shown.IsReadOnly;
        _answers = shown.Actions;
        _wrapsLines = shown.WrapsLines;
        Heard(shown.Inputs);

        if (was is null)
        {
            TakenUp();
        }
        else
        {
            if (was.Style != shown.Style || was.IsReadOnly != shown.IsReadOnly || was.WrapsLines != shown.WrapsLines || was.Inputs != shown.Inputs)
                Relaid();
        }

        HoldWritten(shown.AsWritten);
    }

    /// <summary>How the content is shown, as whatever shows it last said; null until it first says (<see cref="Show"/>).</summary>
    public ShownAs? ShownAs => _shownAs;

    /// <summary>Whether nobody may write in the content: what is read can still be picked out and copied.</summary>
    public bool IsReadOnly => _readOnly;

    /// <summary>
    /// Lays what is shown again, because something it reads and nothing watches has moved on — the data a binding in it reads — and says it
    /// is to be drawn again. Nothing laid yet is laid by the first room it is given.
    /// </summary>
    public void Refresh()
    {
        Forget();
        if (_laidFor <= 0) return;

        Relay();
        Tell(ContentChanged.Drawn);
    }

    /// <summary>
    /// The document held taken up as it stands, the first time the content is shown — what can be taken back, whether it was saved, and where its
    /// view stood in it where a page put the caret before anything showed it — and laid once something says how much room it has.
    /// </summary>
    private void TakenUp()
    {
        _shows = true;

        // Whatever was laid before it was shown was laid for no look and no say in how lines wrap: none of it is set down again as it was.
        Forget();

        _at = null;

        FreshStart();
    }

    /// <summary>
    /// The content read as it now stands, from the start: a document taken up or loaded, or the same one read as another language — the caret where
    /// reading starts, and nothing of what came before to take back or find.
    /// </summary>
    private void FreshStart()
    {
        CaretWhereReadingStarts();
        Begin();
        _find?.Stop();
    }

    /// <summary>
    /// The content laid again for how it is now shown, keeping what is being written and where — once something has said how much room it has;
    /// before that, the first room it is given lays it.
    /// </summary>
    private void Relaid()
    {
        Refresh();
        if (_laidFor > 0 && HasCaret) TakeCaret(this.State.Caret);
    }

    /// <summary>
    /// The source, the caret, what is picked out and what is shown as typed: where the view of the document (<see cref="Editor"/>) stands — the
    /// one place that says so, which this lays out by and moves.
    /// </summary>
    internal EditState State => this.Editor.State;

    /// <summary>What the content is laid out as. Always something: a builder always makes a layout.</summary>
    internal Laid Laid => _laid;

    /// <summary>The place the caret stands at — found from its offset when first asked — or null where it stands where no place is.</summary>
    internal CaretPlace? At => (_at ??= PlaceSeenAt(this.State.Caret) ?? default) is { Exists: true } place ? place : null;

    /// <summary>
    /// How much room the content has, in its own coordinates: the room it was given — less, where it scrolls itself, the room kept round it at
    /// either side (<see cref="ContentView.Inset"/>), which is part of the view it scrolls through rather than of the page it is laid on.
    /// </summary>
    internal double Room => Math.Max(1, (_laidFor > 0 ? _laidFor : UnsaidRoom) - (View.Scrolls ? View.Sides : 0));

    /// <summary>Says how much room the content has, and lays it out again where that is not what it was laid for.</summary>
    internal void Fit(double room)
    {
        if ((room == _laidFor || Math.Abs(room - _laidFor) <= 0.5) && _laid.Tree.Count > 0) return;

        _laidFor = room;
        Relay();
    }



    /// <summary>Lays it out again from the state as it now stands.</summary>
    internal void Relay()
    {
        _laid = LaidOut(this.State);

        // Which place the caret stood at is only true of the tree it was taken from: in this one it is found again from its offset,
        // when something asks.
        _at = null;

        // The view kept inside the page as it is now laid, and what shows it told how long the page has come to, whether or not that moved it.
        if (View.Scrolls) View.Kept();
        Repick();
        Recornered();

        Prerendered();

        // What the reader moved to in a long document, laid now, is brought onto the page.
        if (_revealed is { } shown)
        {
            _revealed = null;

            // A box slid away from it slides to it first, which lays it again.
            SlideOnto(shown);
            var at = CaretSeenAt(shown);
            if (!at.IsEmpty) Reveal(at);
        }
    }

    /// <summary>
    /// <paramref name="state"/> laid out as it is being shown, read only where <paramref name="readOnly"/> says so rather
    /// than as the content stands — which is what a picture of it is taken as.
    ///
    /// <para>
    /// A builder that falls over is its runner's to catch, and shows the block as written with why. What falls over before
    /// any builder has a tree to be given — the reading itself — is caught here, and shown as written with why the same
    /// way, by the builder that does nothing else (<see cref="UnreadBuilder"/>).
    /// </para>
    /// </summary>
    internal Laid LaidOut(EditState state, bool? readOnly = null, SourceParser? reading = null)
    {
        var only = readOnly ?? _readOnly;

        try
        {
            // The content as it is shown is laid as far as the reader has looked, where it is long enough to be shown a stretch at a
            // time. A picture of it — laid read-only, whatever it is shown as — is of the whole of it.
            var language = Language(_named);
            var parser = reading ?? this.Parser;
            if (readOnly is null && parser.Stretched) return Windowed(language, parser, state, _style, Room, only);
            if (readOnly is null) Closed();

            // Content whose language lays it where it is seen is laid whole, but put together only where the reader reaches: what the
            // reader moved to and has not been laid is brought onto the page once it is.
            if (readOnly is null && language.LaidWhereSeen)
            {
                _layingSeen = true;
                try
                {
                    var laid = LayWhole(_named, state, _style, Room, only, parser);
                    _seen = _shown;
                    if (_reveal is { } target && _seen is { } seen && this.LaidAt(seen, target)) (_revealed, _reveal) = (target, null);
                    return laid;
                }
                finally
                {
                    _layingSeen = false;
                }
            }

            if (readOnly is null) _seen = null;
            return LayWhole(_named, state, _style, Room, only, parser);
        }
        catch (Exception error)
        {
            return Unreadable((reading ?? _source)?.AllWritten() ?? this.EditedDocument.ToString(), 0, Str.Format("Markdown.Content.CouldNotRead", error.Message), _style, only, Room);
        }
    }

    /// <summary>Where an edit is landing, for the language it lands in to make what it will of it.</summary>
    internal Landing Landing => this.LandingOn(this.State);

    /// <summary>
    /// An edit landing on <paramref name="state"/> in what is laid now: the language the content is written in, what its stages keep, and the whole
    /// document's tree, read only when the edit asks for it.
    /// </summary>
    private Landing LandingOn(EditState state)
    {
        var (language, parser) = (Language(_named), this.Parser);
        return new Landing(state, _laid, this.At)
        {
            WrittenIn = WrittenInMarkdown ? null : language,
            Memories = this.MemoryOf,
            Whole = new Lazy<ContentPart>(() => ContentPart.Of(parser.WholeTree())),
        };
    }

    // ── Applying an edit ────────────────────────────────────────────────────

    /// <summary>The root parser of the source shown: the one way anything is written to it — null before anything is shown.</summary>
    private SourceParser? _source;

    /// <summary>The root parser of the source shown, for what checks how the source is read — null before anything is shown.</summary>
    internal SourceParser? RootParser => _source;

    /// <summary>
    /// The parser of what is shown, which holds what is written: asked whatever the engine needs to know of it (its length, its lines, what a
    /// copy carries), and handed every change to write. The document's own version is taken up only where something else wrote it.
    /// </summary>
    private SourceParser Parser => this.Rooted(Language(_named), _named, _source?.Source ?? this.EditedDocument.Current);

    /// <summary>
    /// The source its parser holds, as it now stands — for the tests that look at what was written. Nothing in the engine reads it: what is written
    /// is asked of the parser (<see cref="Written"/>).
    /// </summary>
    internal ContentDocument WrittenSource => this.Parser.Source;

    /// <summary>The version of what is written the last state stood in was laid from — how a state tells a change written from a caret moved.</summary>
    private ContentDocument? _applied;

    /// <summary>
    /// The root parser of <paramref name="document"/> written in <paramref name="language"/>: the one that holds it — or holds the version it
    /// was made from by one change, which it takes up, reading again what the change reached — and otherwise one loaded for it, which reads it
    /// from nothing: a document loaded or handed over, or another language shown.
    /// </summary>
    private SourceParser Rooted(ContentLanguage language, string? named, ContentDocument document)
    {
        // The same language goes on being read by the parser that reads it, which reads again only what differs: a document made from what it holds by
        // the change it carries, or any other — another version of the file, a copy with a word changed — by what differs from what it holds.
        if (_source is { } source && ReferenceEquals(source.Shown.Language, language))
        {
            if (!ReferenceEquals(source.Source, document)) this.Adopting(source, document);
            return source;
        }

        var reading = new SourceReading(language, named ?? string.Empty, WindowedFrom, StretchLength);
        return _source = language.Source?.Invoke(document, reading) ?? new SourceParser(document, reading);
    }

    /// <summary>
    /// Writes <paramref name="change"/> — the one way the engine writes — and stands where it leaves the caret: what the language where it
    /// landed said a key or a control means, or the engine's own answer for a key, a paste or a drop. Nothing, where the host or the language
    /// refuses it.
    /// </summary>
    /// <param name="at">Which place the caret stands at, where a step has just said; -1 for the innermost place at its offset.</param>
    internal void Rewrite(ContentChange change, bool notify, CaretPlace? at = null)
    {
        if (this.Rewritten(change) is { } next) Apply(next, notify, at);
    }

    /// <summary>
    /// Where <paramref name="change"/> leaves things: written by the source's parser, the caret, what is picked out and what is shown as written
    /// standing where the change puts them, carried through what the language spelled — or, for a change writing nothing, only those moved.
    /// Null where the host or the language refuses it, and nothing is written.
    /// </summary>
    private EditState? Rewritten(ContentChange change) =>
        change.Writes.Count == 0 ? this.State.Placing(change)
        : this.Rewrote(change) is { } rewrite ? StateAfter(change, rewrite)
        : null;

    /// <summary>
    /// Hands <paramref name="change"/> to the source's parser (<see cref="ITranspile"/>), with the caret where it stands — what the parser wrote,
    /// or null where the host that owns what is written, or the language, refuses it. Every window reading from the parser takes in what the
    /// background read of the version before first, and reads on from the one written after.
    /// </summary>
    private SourceRewrite? Rewrote(ContentChange change)
    {
        var before = this.State;

        // A host that owns what is written may refuse it, before any of it is.
        if (this.Events?.OnBeforeChange(before, change) == false) return null;

        var parser = this.Parser;
        ContentWindow?[] reading = [_window is { } window && parser.Keeps(window.Parser) ? window : null,
                                    _whole is { } whole && parser.Keeps(whole.Parser) && !ReferenceEquals(whole, _window) ? whole : null];

        foreach (var read in reading)
        {
            if (read is null) continue;

            read.Reading?.Cancel();
            Received(read);
        }

        if (parser.Rewrite(change, before.Caret) is not { } rewrite) return null;

        foreach (var read in reading) read?.Restarted();
        return rewrite;
    }

    /// <summary>
    /// The state <paramref name="asked"/> leaves, written as <paramref name="rewrite"/> says: the caret, what is picked out and what is shown as
    /// written where the change put them, each carried through what the language spelled differently (<see cref="Respelled"/>).
    /// </summary>
    internal static EditState StateAfter(ContentChange asked, SourceRewrite rewrite)
    {
        var (source, written) = (rewrite.Source, rewrite.Written);
        int Spelt(int offset) => Math.Clamp(Respelled(asked, written, offset), 0, source.Length);

        EditRange Range(EditRange range) => Spelt(range.Start) is var start ? new EditRange(start, Math.Max(0, Spelt(range.End) - start)) : range;

        IReadOnlyList<EditRange> picked = asked.Chooses is { } whole ? new WholeRanges([.. whole.Select(Range)])
                                          : asked.PicksOut is { } ranges ? [.. ranges.Select(Range)]
                                          : [];
        var shown = asked.Raw is { } raw ? new RawZone(Spelt(raw.Start), Spelt(raw.End)) : (RawZone?)null;

        return new EditState(Spelt(asked.Caret), picked, shown);
    }

    /// <summary>
    /// Where <paramref name="offset"/>, counted in what <paramref name="asked"/> would have written, stands in what <paramref name="written"/>
    /// wrote — the two writing in the same places, each write of the second the language's spelling of its counterpart. A place inside, or
    /// at the end of, words the language spelled otherwise stands after what was written for them: the next place after an insertion.
    /// </summary>
    private static int Respelled(ContentChange asked, ContentChange written, int offset)
    {
        if (ReferenceEquals(asked, written)) return offset;

        var (askedMoved, writtenMoved) = (0, 0);

        foreach (var (one, other) in asked.Writes.Zip(written.Writes).OrderBy(pair => pair.First.Start))
        {
            var start = one.Start + askedMoved;
            if (offset < start) break;

            if (offset <= start + one.WrittenLength && one.Meant && one.Text != other.Text) return one.Start + writtenMoved + other.WrittenLength;

            askedMoved += one.WrittenLength - one.Length;
            writtenMoved += other.WrittenLength - other.Length;
        }

        return offset + writtenMoved - askedMoved;
    }

    /// <summary>What writing over a block came to, written — and the block it leaves picked out, where it then stands.</summary>
    private void Columned((ContentChange Change, ColumnRanges Block)? written, ColumnRanges block, bool notify)
    {
        if (written is not var (change, after) || this.Rewritten(change) is not { } next) return;

        Apply(next with { Selected = after, Caret = after.CaretOffset }, notify);
    }

    /// <param name="at">
    /// Which place the caret is standing at, when a step has just said. -1 otherwise, which puts it back at the innermost place
    /// at its offset — where a reader who has just typed, clicked or jumped is.
    /// </param>
    /// <param name="from">
    /// Where this stood before, where that is not where its view stands now — a document or a view of it just taken up, which stands in it already
    /// while what is laid is still of what came before.
    /// </param>
    internal void Apply(EditState next, bool notify, CaretPlace? at = null, EditState? from = null)
    {
        next = Held(Left(next));
        var before = from ?? this.State;



        // What an edit leaves picked out as whole things is chosen as a press on them chooses them: no caret stands in it.
        if (next.Selected is WholeRanges) _chosenWhole = next.Selection;

        // A version is the same document or another one: comparing what two of them say would cost what the document holds, and
        // every edit makes a new version while everything that writes nothing keeps the one it had.
        var source = this.Parser.Source;
        var wrote = _applied ?? source;
        // Nothing laid from any version yet is a change too: what is written is taken up for the first time.
        var changed = !ReferenceEquals(source, _applied);
        _applied = source;
        var resized = changed || next.Raw != before.Raw;
        var was = (before.Caret, this.At);

        // The view of the document stands where this now does — said to whoever listens once it is laid out by it.
        this.Editor.Stand(next);

        // A caret, or what is picked out, gone past what a long document has laid yet is laid out to — which is how a search
        // found further down, a jump to the end or a line, and choosing everything all come to be on the page.
        // A caret come onto a line a fold hides opens what hid it, which lays the content out again.
        if (_editor is { } viewed && ReferenceEquals(viewed.Document, _edited)) viewed.Folds.Reveal(this.State.Caret);

        var relaid = resized || Reaches(next);
        if (relaid) Relay();

        // A place is only ever true of the tree it was taken from, so one handed in from before laying out again says nothing
        // about the tree there is now — and the caret goes back to the innermost place at its offset. That is also why nothing
        // has to remember to clear it.
        _at = relaid || at is null ? PlaceSeenAt(this.State.Caret) ?? default : at;

        // The caret moved where it stands at another offset, or is drawn somewhere else at the same one: a place of a tree laid again is another
        // place, even where it is drawn just where it was.
        var moved = was.Caret != this.State.Caret || !Drawn(was.At, this.At);

        // What the reader wrote is a step to take back; anything that left what is written alone starts the next one.
        if (notify && changed) Recorded();
        else if (!changed) Stayed();

        this.Editor.Told(before);

        Tell(moved || changed ? ContentChanged.Drawn | ContentChanged.Typed : ContentChanged.Drawn);

        if (moved) Tell(ContentChanged.Caret);
        if (notify && changed) RaiseSourceChanged(new ContentSourceChange(wrote, source, this.State, ContentChangeKind.Written));
    }

    /// <summary>Whether a caret standing at <paramref name="was"/> and one at <paramref name="now"/> are drawn as one caret — or both stand at no place.</summary>
    private static bool Drawn(CaretPlace? was, CaretPlace? now) =>
        (was, now) switch
        {
            (null, null) => true,
            ({ } before, { } after) => before.Trailing == after.Trailing && before.CaretRect() == after.CaretRect(),
            _ => false,
        };

    /// <summary>
    /// Stops showing a run of text as written once the caret has left it. Only a stretch that is exactly a run of text — one the
    /// content itself opened (a command half typed) is the content's own business to close.
    /// </summary>
    private EditState Left(EditState next)
    {
        if (next.Raw is not { } zone || zone.Holds(next.Caret)) return next;

        var run = _laid.Root.SelfAndDescendants().Any(piece =>
            piece.Words is not null && piece.Part is { } part && part.Start == zone.Start && part.End() == zone.End);

        return run ? next with { Raw = null } : next;
    }

    /// <summary>
    /// The content with the caret put at <paramref name="offset"/>, as a press or a step puts it: what was shown as written and is left
    /// behind drawn again, and words drawn other than as written — a value as its format sets it — shown as the characters written where
    /// the caret has come into them, as a press on them shows them; so a step into a value finds the number it is about to type into, not
    /// what it is drawn as. Only where the caret is put: nothing picked out or written goes through here.
    /// </summary>
    private EditState CaretPlaced(int offset)
    {
        var next = Left(this.State.MoveCaretTo(offset));
        if (_readOnly || next.Raw is not null) return next;

        return _laid.Root.RestatedAt(next.Caret) is { Part: { } part } ? next with { Raw = new RawZone(part.Start, part.End()) } : next;
    }

    /// <summary>
    /// What the stretch shown as written said before the step being written in it began — read from what taking that step back would
    /// put back (<see cref="EditHistory.Begun"/>), so a drawing sized by it can stand still while it is typed. Null where nothing is shown
    /// as written, or the step wrote somewhere else.
    /// </summary>
    private string? ShownBefore()
    {
        if (this.State.Raw is not { } zone || History.Begun(this.EditedDocument.Current, _last, this.Parser.Source) is not var (begun, written)) return null;

        var (start, removed, added) = (written.Start, written.Length, written.WrittenLength);
        if (start > zone.End || start + added < zone.Start) return null;

        // Each end of the stretch where it stood before the step: as it is in front of what was written, moved back past it after it,
        // and at its start within it — a value begun after its colon was written with the space before it.
        int Back(int at, bool end) => at <= start ? at
                                    : at >= start + added ? at - added + removed
                                    : start + (end ? removed : 0);

        var (from, to) = (Back(zone.Start, end: false), Back(zone.End, end: true));
        return from <= to && to <= begun.Length ? begun.Slice(from, to - from) : null;
    }

    // ── The caret ───────────────────────────────────────────────────────────

    /// <summary>Puts the caret at one particular place — what a press and a step both mean — or, given none, the innermost of the places at <paramref name="offset"/>.</summary>
    internal void TakeCaret(int offset, CaretPlace? at = null)
    {
        Apply(CaretPlaced(Snap(offset)), notify: false, at);
        HasCaret = true;
        Tell(ContentChanged.CaretTaken);
    }

    /// <summary>Moves the caret one stop. False when it ran off an end, where there is nowhere further to go.</summary>
    internal bool MoveCaret(bool forward, bool extend = false)
    {
    var moving = MovingEnd(extend);
    var from = (Offset: moving, At: moving == this.State.Caret ? this.At : null);
        if (StepFrom(from, forward) is not { } to) return false;

        // In a document read as drawn the caret moves where it is seen to move: a place only markup parts from where it stands — the end of
        // one run's words and the start of the next's, the tag closing the last of them — is passed over, as a word processor passes over it.
        if (ReadsAsDrawn)
            for (var passed = 0; passed < 64 && Seen(to.Offset, from.Offset) && StepFrom(to, forward) is { } further; passed++) to = further;

        MoveTo(to.Offset, to.At, extend);
        return true;
    }

    /// <summary>
    /// One step on from a caret at <paramref name="from"/> — its offset, and the place it stands at or none: between letters where it stands among
    /// words or in a stretch being typed (<see cref="Lettered"/>); else beside the place it stands at, or — for a caret standing where none is, which
    /// is what a stretch shown as its own characters leaves behind — to the nearest one past its offset. Content a binding supplied is stepped over:
    /// nobody wrote it here, so there is nowhere in it to write. Null where there is nowhere further to go.
    /// </summary>
    private (int Offset, CaretPlace? At)? StepFrom((int Offset, CaretPlace? At) from, bool forward)
    {
        // A stretch being shown as its characters is text, and moves like text: one character at a time. Stepping by layout stops cannot reach
        // into it — every position inside maps to the one point where it sits in the laid-out content — so the caret would jump clean over the
        // thing the reader had just asked to see, which is the only place they wanted to edit.
        if (Lettered(from.Offset, forward) is { } letter) return (letter, null);

        var root = _laid.Root;
        var next = from.At is { } place ? root.CaretPlaceBeside(place, forward) : root.CaretPlacePast(from.Offset, forward);
        while (next is { } over && Supplied(over.Against)) next = root.CaretPlaceBeside(over, forward);

        return next is { } landed ? (landed.Offset, landed) : null;
    }

    /// <summary>Whether a caret at <paramref name="offset"/> is drawn where one at <paramref name="other"/> is: the same line, the same point along it.</summary>
    private bool Seen(int offset, int other)
    {
        var (here, there) = (CaretSeenAt(offset), CaretSeenAt(other));
        return !here.IsEmpty && Math.Abs(here.X - there.X) < 0.5 && Math.Abs(here.Y - there.Y) < 0.5 && Math.Abs(here.Height - there.Height) < 0.5;
    }

    /// <summary>
    /// The caret at <paramref name="offset"/> as drawn: where its source is drawn more than once — a header on every page — at the one nearest where
    /// the reader last saw the caret (<see cref="_caretSeen"/>), so a caret put in page two's header stays there rather than going to page one's.
    /// </summary>
    private LayoutRect CaretSeenAt(int offset) => _caretSeen is { } near ? _laid.Root.CaretRect(offset, near) : _laid.Root.CaretRect(offset);

    /// <summary>
    /// The place a caret at <paramref name="offset"/> stands at: the innermost there — or, where the same words are drawn more than once (a header
    /// on every page), the copy of that place nearest where the caret was last seen. Only copies compete: places where two pieces meet — the end
    /// of one and the start of the next, one unit's end and the next one's start — stand for different things, and the innermost of them is meant.
    /// Null where no place is there.
    /// </summary>
    private CaretPlace? PlaceSeenAt(int offset)
    {
        var here = _laid.Root.PlacesStandingAt(offset);
        if (here.Count == 0) return null;

        var innermost = here[0];
        if (_caretSeen is not { } near || innermost.Against.Part is not { } part || innermost.CaretRect() is not { IsEmpty: false } at) return innermost;

        var (best, distance) = (innermost, Math.Abs(at.Y - near));
        for (var other = 1; other < here.Count; other++)
            if (here[other].Against.Part is { } copied && copied.Start == part.Start && copied.Length == part.Length
                && here[other].CaretRect() is { IsEmpty: false } copy && Math.Abs(copy.Y - near) < distance)
                (best, distance) = (here[other], Math.Abs(copy.Y - near));

        return best;
    }

    /// <summary>
    /// Where a key moves from: the caret — or, stretching what is picked out, the end of it away from where it was begun, which is its start where
    /// it was picked out backwards. The caret stands at a stretch's end whichever way it was made, so stepping from it would only ever move that end.
    /// </summary>
    private int MovingEnd(bool extend)
    {
        if (!extend || !this.State.HasSelection) return this.State.Caret;

        var (start, end) = (this.State.SelectionStart, this.State.SelectionStart + this.State.SelectionLength);
        return Anchor == end ? start : Anchor == start ? end : this.State.Caret;
    }

    /// <summary>Up and down — across a fraction bar, out of a script, from a note to the word under it.</summary>
    internal bool MoveCaretVertically(bool up, bool extend = false)
    {
        if (_laid.Root.StepVertical(MovingEnd(extend), up) is not { } next) return false;

        MoveTo(next, _laid.Root.CaretPlaceAt(next), extend);
        return true;
    }

    /// <summary>Puts the caret at <paramref name="offset"/>, or stretches what is picked out to it.</summary>
    internal void MoveCaretTo(int offset, bool extend = false) => MoveTo(Snap(offset), null, extend);

    private void MoveTo(int offset, CaretPlace? at, bool extend)
    {
        // Extending is about a stretch of source, and a stretch has no places — which of the marks at its far end the caret
        // would have been drawn as says nothing about what is picked out.
        if (!extend && Unpick()) Chosen();

        if (extend) ExtendSelectionTo(offset);
        else Apply(CaretPlaced(offset), notify: false, at);
    }

    private int Snap(int offset)
    {
        var clamped = Math.Clamp(offset, 0, this.Parser.LengthWritten);

        // Sent onto a line a fold hides, it goes there as it is: what hid it opens, and the line is laid.
        if (_editor is { } viewed && ReferenceEquals(viewed.Document, _edited) && viewed.Folds.Hides(clamped)) return clamped;

        // Sent somewhere not laid — the end of a long document — it goes there as it is: the content is laid there, and the place brought
        // onto the page, as it is for a caret put anywhere not laid. What is laid is no guide to where in it a caret may rest.
        if ((_window ?? _seen) is { } window && !this.LaidAt(window, clamped)) return clamped;

        // Inside the stretch being written every character is its own stop, and among words every place between two letters, so the caret
        // goes where it was put, or between the letters nearest it; the settled content snaps to the places a caret may rest.
        return Resting(clamped) ?? _laid.NearestStop(clamped);
    }

    /// <summary>
    /// Where the caret goes one letter on from <paramref name="offset"/>, where there is no layout stop per letter to step by: in a stretch being
    /// typed, the next character; among words, past the whole of the next letter — every character a reference or a code writes for it, never a
    /// place inside them or inside the markup round the words. Null at the edge of either, or where neither stands.
    /// </summary>
    private int? Lettered(int offset, bool forward)
    {
        if (this.State.Raw is { } zone && zone.Holds(offset))
        {
            var next = offset + (forward ? 1 : -1);
            return next >= zone.Start && next <= zone.End ? next : null;
        }

        if (_laid.Root.WordsAt(offset) is not { Words: { } words, Part: { } part }) return null;

        if (words.Letters is null)
        {
            var next = offset + (forward ? 1 : -1);
            return next >= part.Start && next <= part.End() ? next : null;
        }

        return words.Letters.Next(offset - part.Start, forward) is { } between ? part.Start + between : null;
    }

    /// <summary>
    /// Where a caret put at <paramref name="offset"/> rests without a layout stop to snap to: in a stretch being typed, exactly there; among words,
    /// between the two letters nearest it. Null where neither stands.
    /// </summary>
    private int? Resting(int offset)
    {
        if (this.State.Raw is { } zone && zone.Holds(offset)) return offset;
        if (_laid.Root.WordsAt(offset) is not { Words: { } words, Part: { } part }) return null;

        return words.Letters is null ? offset : words.Letters.Nearest(offset - part.Start) is { } between ? part.Start + between : null;
    }

    // ── Typing ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Writes text at the caret: whatever the language it lands in makes of it, and failing that the characters themselves,
    /// spliced in where the caret is.
    /// </summary>
    internal void Write(string text)
    {
        if (Unwritable) return;

        // Over a block of columns, on every line of it, whatever the language would make of a key at one place.
        if (this.State.Selected is ColumnRanges block)
        {
            Columned(ColumnSelection.Written(this.State, block, text), block, notify: true);
            return;
        }

        Rewrite(Edited(EditKind.Typing, text, Landing) ?? ByDefault(EditKind.Typing, text, Landing), notify: true);
    }

    /// <summary>
    /// Writes <paramref name="text"/> over a stretch of the source as typing it there would — the language's rule, through the
    /// same edit handling a key goes through — and leaves the caret where it was. What a press means when it is an edit
    /// somewhere other than the caret: a tick on a task's box.
    /// </summary>
    internal void WriteOver(int start, int length, string text)
    {
        if (_readOnly) return;

        var over = this.State.Select(start, length);
        var landing = this.LandingOn(over);
        var written = Edited(EditKind.Typing, text, landing) ?? ByDefault(EditKind.Typing, text, landing);
        var caret = this.State.Caret >= start + length ? this.State.Caret + text.Length - length : this.State.Caret;

        Rewrite(written with { Caret = caret, Chooses = null, PicksOut = null }, notify: true);
    }

    /// <summary>
    /// Writes <paramref name="change"/> exactly as it is given — what was written somewhere else, already in this document's own
    /// characters, so nothing a language makes of a key typed here is made of it — as writing that can be taken back, with the caret
    /// just after it, so the next one written there carries on the same step.
    /// </summary>
    internal void WriteAsGiven(ContentChange change)
    {
        if (change.Writes.Count == 0) return;

        Rewrite(change with { Caret = Wrote(change).End }, notify: true);
    }

    /// <summary>
    /// Inserts text at the caret, replacing any selection — how a palette key types itself. <paramref name="caretBack"/> walks
    /// the caret into a template's first hole.
    /// </summary>
    internal void Insert(string text, int caretBack = 0)
    {
        if (Unwritable) return;

        // Something picked out and a construct with a hole in it: what you picked goes in the hole.
        if (this.State.HasSelection && WrapSelectionInto(text, caretBack)) return;

        // A palette key and a pasted formula land in a construct the same way a typed character does. Only when the template
        // wants the caret walked back into a hole of its own, which is about the text and not the structure.
        if (caretBack == 0 && Edited(EditKind.Typing, text, Landing) is { } written) { Rewrite(written, notify: true); return; }

        Rewrite(this.State.Inserting(text, caretBack), notify: true);
    }

    /// <summary>
    /// Puts what is selected into the hole of <paramref name="template"/> the caret would have gone to. Which hole needs no new
    /// information: <paramref name="caretBack"/> already says where a key expects to be typed next — a <c>\frac</c> pressed
    /// over a selected <c>3+7</c> puts it in the numerator.
    /// </summary>
    private bool WrapSelectionInto(string template, int caretBack)
    {
        var at = template.Length - caretBack;
        if (at <= 0 || at >= template.Length) return false;
        if (template[at - 1] != '{' || template[at] != '}') return false;

        Rewrite(this.State.Inserting(template[..at] + this.WrittenPicked() + template[at..]), notify: true);

        // The template's other arguments are still empty, and the builder has just drawn a hole in each. Selecting the first is
        // what makes the next keystroke fill it.
        SelectNextPlaceholder();
        return true;
    }

    /// <summary>What is picked out, as written — stretches joined in order, a block of columns a line of it a line — asked of the parser.</summary>
    internal string WrittenPicked() => this.State.Selected is ColumnRanges block
        ? this.Parser.ColumnsWritten(block)
        : string.Concat(this.State.Selection.Select(range => this.Parser.WrittenBetween(range.Start, range.Length)));

    /// <summary>Wraps the selection, or inserts the pair at the caret.</summary>
    internal void Wrap(string before, string after)
    {
        if (Unwritable) return;

        Rewrite(this.State.Wrapping(before, after), notify: true);
    }

    /// <summary>Backspace; un-renders a construct drawn from more source than it shows rather than deleting a character of it. False (nothing to delete) is the host's cue to remove the content itself.</summary>
    internal bool Backspace()
    {
        if (Unwritable) return false;

        if (this.State.Selected is ColumnRanges block)
        {
            Columned(ColumnSelection.Erased(this.State, block, forward: false), block, notify: true);
            return true;
        }
        if (Edited(EditKind.Erasing, string.Empty, Landing) is { } erased) { Rewrite(erased, notify: true); return true; }
        if (this.State is { Caret: 0, SelectionLength: 0 }) return false;

        Rewrite(ByDefault(EditKind.Erasing, string.Empty, Landing), notify: true);
        return true;
    }

    /// <summary>Forward delete. False when the caret is already at the end.</summary>
    internal bool Delete()
    {
        if (Unwritable) return false;

        if (this.State.Selected is ColumnRanges block)
        {
            Columned(ColumnSelection.Erased(this.State, block, forward: true), block, notify: true);
            return true;
        }

        // Asked before the end of the source is: past the last thing written in a diagram is its end, and a delete handed back to
        // the document from there takes whatever the document has next.
        if (Edited(EditKind.Deleting, string.Empty, Landing) is { } erased) { Rewrite(erased, notify: true); return true; }
        if (this.State.Caret >= this.Parser.LengthWritten && !this.State.HasSelection) return false;

        Rewrite(ByDefault(EditKind.Deleting, string.Empty, Landing), notify: true);
        return true;
    }

    /// <summary>Ends whatever is half-written — what Space and Enter mean, and the language's to say; anywhere it says nothing, the separator itself.</summary>
    internal void Settle(string separator)
    {
        if (Unwritable) return;

        // A space goes on every line of a block of columns; a line break lets go of the block and breaks the line the caret is on.
        if (this.State.Selected is ColumnRanges block)
        {
            if (separator != "\n")
            {
                Columned(ColumnSelection.Written(this.State, block, separator), block, notify: true);
                return;
            }

            Apply(this.State.MoveCaretTo(this.State.Caret), notify: false);
        }

        Rewrite(Edited(EditKind.Settling, separator, Landing) ?? ByDefault(EditKind.Settling, separator, Landing), notify: true);
    }

    /// <summary>
    /// Breaks a line inside what is being written — Shift+Enter — as the language says; anywhere it says nothing, a backslash and a
    /// line break written as a palette key writes them.
    /// </summary>
    internal void Break()
    {
        if (Unwritable) return;

        if (Edited(EditKind.Breaking, "\n", Landing) is { } broken) Rewrite(broken, notify: true);
        else Insert("\\\n");
    }

    /// <summary>
    /// <paramref name="words"/> pasted where the caret is, as the language there says — and whether it said anything. Where it says
    /// nothing, they are the host's to write as it writes them.
    /// </summary>
    internal bool Pasted(string words, Lazy<ExportDocument>? shown = null)
    {
        if (Unwritable || Edited(EditKind.Pasting, words, Landing, pasted: shown) is not { } pasted) return false;

        Rewrite(pasted, notify: true);
        return true;
    }

    /// <summary>Moves on to the next place to write in, or back to the one before, where the language says where that is.</summary>
    private bool Tabbed(bool forward)
    {
        if (forward && this.State.Selected is ColumnRanges block)
        {
            Columned(ColumnSelection.Written(this.State, block, "\t"), block, notify: true);
            return true;
        }

        if (Edited(forward ? EditKind.Tabbing : EditKind.TabbingBack, string.Empty, Landing) is not { } tabbed) return false;

        Rewrite(tabbed, notify: true);
        return true;
    }

    /// <summary>Puts something new where the caret is — the Insert key — where the language has something to put there.</summary>
    private bool Inserted()
    {
        if (Edited(EditKind.Inserting, string.Empty, Landing) is not { } inserted) return false;

        Rewrite(inserted, notify: true);
        return true;
    }

    /// <summary>
    /// Uses a control of the mini ribbon opened at <paramref name="at"/>: <paramref name="made"/>, the control's own callback, is handed
    /// the edit as the content stands now — from the piece under the point, its part and that part's root, as the ribbon was asked — and
    /// what it answers is applied as every edit is. False where it answered nothing, or nothing could be written.
    ///
    /// <para>
    /// A language may answer by asking for an edit of the engine's own instead of spelling one out: what a paste comes to at the caret
    /// is the engine's to work out. Words as the reader means them are put into the language's own syntax before any is written.
    /// </para>
    /// </summary>
    internal bool Used(LayoutPoint at, Func<ContentEdit, ContentChange?> made) => Used(_laid.Root.PieceAt(at), made);

    /// <summary>A control used where the caret stands, as a key is: what a toolbar beside the content does with what it offers.</summary>
    internal bool UsedAtCaret(Func<ContentEdit, ContentChange?> made) => Used(default(LayoutPiece), made);

    /// <summary>A control used from <paramref name="from"/> — or, where that is no piece, from the piece the caret stands against.</summary>
    private bool Used(LayoutPiece from, Func<ContentEdit, ContentChange?> made)
    {
        var edit = Walked(EditKind.Choosing, string.Empty, Landing, from);

        // A control's callback is the language's code, run on a click. One that falls over costs the reader that control, not the window.
        ContentChange? said;
        try
        {
            said = made(edit);
        }
        catch
        {
            return false;
        }

        if (said is null || Unwritable) return false;
        if (said.Asked is EditKind.Pasting) return Paste();
        if (said.Asked is not null) return false;

        var language = edit.Part is null ? null : ContentLanguages.WrittenIn(edit.Root);
        if (said.Writes.Any(write => write.Meant) && language is null) return false;

        Rewrite(said, notify: true);
        return true;
    }

    /// <summary>Puts the caret in the next place still waiting to be written in, so an inserted construct can be filled by typing and tabbing. False when there is none.</summary>
    internal bool SelectNextPlaceholder(bool forward = true)
    {
        if (_readOnly) return false;

        // Read off what was drawn rather than off the text: a hole is a symbol the builder put there, and the source it stands
        // over is the empty braces the reader actually wrote.
        var holes = _laid.Holes;
        if (holes.Count == 0) return false;

        // From wherever the caret is, wrapping round — the last hole tabs back to the first, because a construct being filled in
        // is a loop until it is finished.
        var here = this.State.HasSelection ? this.State.SelectionStart : this.State.Caret;
        var next = forward
            ? holes.FirstOrDefault(hole => hole.Sits().Start > here, holes[0])
            : holes.LastOrDefault(hole => hole.Sits().Start < here, holes[^1]);

        // The caret goes into the hole rather than over it. A hole covers nothing — that is what makes it a hole — so what gets
        // typed lands inside the braces and it stops being one.
        TakeCaret(next.Sits().Start);
        return true;
    }

    // ── Selection ───────────────────────────────────────────────────────────

    /// <summary>Where what is picked out runs from.</summary>
    internal int Anchor { get; set; }

    /// <summary>
    /// How far down the content the caret was last seen — where a press put it, or where it was last brought into view — or null before either:
    /// which of several places drawing the same source it stands at.
    /// </summary>
    private double? _caretSeen;

    /// <summary>Selects a source range, snapped out to whole constructs.</summary>
    internal void Select(int start, int length)
    {
        if (length <= 0) { ClearSelection(); return; }

        var (from, snapped) = _laid.Root.Snap(start, length, ByLetter);

        var next = this.State.Select(from, snapped);
        if (!Unpick() && next.Selection.SequenceEqual(this.State.Selection)) return;

        Apply(next, notify: false);
        Chosen();
    }

    /// <summary>Picks nothing out.</summary>
    internal void ClearSelection()
    {
        var unpicked = Unpick();
        if (!this.State.HasSelection && !unpicked) return;

        Apply(this.State.Select(0, 0), notify: false);

        Chosen();
    }

    /// <summary>
    /// Stretches what is picked out to <paramref name="offset"/>. Where nothing is picked out yet, it runs from the caret: Shift
    /// and an arrow start there, wherever the caret was put since the last press.
    /// </summary>
    internal void ExtendSelectionTo(int offset)
    {
        if (!this.State.HasSelection) Anchor = this.State.Caret;

        Select(Math.Min(Anchor, offset), Math.Abs(offset - Anchor));
    }

    /// <summary>What was last chosen whole — pieces pressed, not characters dragged over — so what is picked out can say whether it still is.</summary>
    private IReadOnlyList<EditRange> _chosenWhole = [];

    /// <summary>
    /// Whether what is picked out is whole things drawn — a slice, a node — chosen as they are rather than characters dragged over.
    /// Nothing is being written in, so there is no caret.
    /// </summary>
    internal bool ChoseWhole => this.State.HasSelection && this.State.Selection.SequenceEqual(_chosenWhole);

    /// <summary>Takes a selection worked out over the layout tree, in the source's own offsets.</summary>
    internal void SelectNodes(ContentSelection selection)
    {
        if (selection.IsEmpty) { ClearSelection(); return; }

        SelectRanges([.. selection.Ranges.Select(range => new EditRange(range.Start, range.Length))]);
        _chosenWhole = this.State.Selection;
    }

    /// <summary>Picks out exactly <paramref name="ranges"/>, several stretches at once — false where that is what was picked out already.</summary>
    internal bool SelectRanges(IReadOnlyList<EditRange> ranges)
    {
        var next = this.State.Select(ranges);
        if (!Unpick() && next.Selection.SequenceEqual(this.State.Selection)) return false;

        Apply(next, notify: false);
        Chosen();
        return true;
    }

    /// <summary>Whether <paramref name="offset"/> falls inside one of the selected stretches.</summary>
    internal bool Covers(int offset) =>
        this.State.Selection.Any(range => offset >= range.Start && offset <= range.End);

    /// <summary>
    /// What moving what is picked out to <paramref name="to"/> would produce: the source as it would read, where the caret
    /// would be, and the stretch the move wrote — which is what the preview is laid out from and what letting go settles.
    ///
    /// <para>
    /// Null when nothing is picked out, when the drop is inside what is being carried (emptying it first would leave
    /// nowhere to put it), or when the language said a move means nothing there.
    /// </para>
    /// </summary>
    internal Moved? Moving(int to)
    {
        if (Carried(to) is not { Writes.Count: > 0 } change) return null;

        // A write describes a stretch of the source, and a move over content a binding supplied does not: those lines
        // were never written here, so the place they would be dropped at is no offset of the source. Refused here and
        // the drawing stands as it was, which is what every other write does when it cannot be spelled — rather than
        // being handed on to be cut out of a source that is shorter than the cut.
        if (change.Writes.Any(write => write.Start < 0 || write.End > this.Parser.LengthWritten)) return null;

        // The same move as the one shown is the same picture: asked of the change, never of what it comes to.
        if (_previewOf is { } shown && shown.Change.Caret == change.Caret && shown.Change.WritesAlike(change)) return shown;

        // Written by a parser of its own, forked from the source's: what the reader sees meanwhile is that one's, and letting go makes it the source's.
        var fork = this.Parser.Forked();
        if (fork.Rewrite(change, this.State.Caret) is not { } rewrite) return null;

        return new Moved(StateAfter(change, rewrite), change, Wrote(change), fork);
    }

    /// <summary>
    /// What the language a carry is let go in says the move is (<see cref="IOnMove"/>) — or, where it says nothing, the
    /// characters carried, emptied from where they were and written in at the drop.
    /// </summary>
    private ContentChange? Carried(int to)
    {
        // A carry of a language's own is that language's to let go, and only in its own content: anywhere else it goes nowhere.
        if (_carry is { } carry)
        {
            if (OwnMove(carry, to) is not var (onMove, ownMove, own)) return null;

            ContentChange? answered;
            try
            {
                answered = onMove.Move(ownMove);
            }
            catch
            {
                return null;
            }

            return answered;
        }

        var ranges = this.State.Selection
            .Where(range => range.Length > 0 && range.Start >= 0 && range.End <= this.Parser.LengthWritten)
            .OrderBy(range => range.Start)
            .ToList();

        if (ranges.Count == 0) return null;

        var (piece, part, root) = Reached(Landing, _dropOver);
        var move = new ContentMove(ranges, to, Landing, piece, part, root) { At = _dropPoint };

        var language = part is null ? null : ContentLanguages.WrittenIn(root);

        // A language that falls over being asked is a language that said nothing: a drop nothing can be asked about is
        // still a drop of characters, which is what the default is.
        ContentChange? said;
        try
        {
            said = language?.Editing.OnMove?.Move(move) ?? Carrying(move);
        }
        catch
        {
            said = Carrying(move);
        }

        // Words as the reader means them are the language's to spell, which the source's parser asks it as it writes them: where nothing names
        // the language they land in, nothing can spell them.
        return said is not null && language is null && said.Writes.Any(write => write.Meant) ? null : said;
    }

    /// <summary>
    /// A carry of a language's own let go at <paramref name="to"/>: that language, what it answers moves with, and the move told to it —
    /// null where it is over anything but the content it was picked up in, where it goes nowhere.
    /// </summary>
    private (IOnMove OnMove, ContentMove Move, ContentLanguage Own)? OwnMove(ContentCarry carry, int to)
    {
        var (piece, part, root) = Reached(Landing, _dropOver);

        if (part is null || !Equals(ReadingOf(root.Node), _carriedIn)
            || ContentLanguages.WrittenIn(root) is not { } own || own.Editing.OnMove is not { } onMove) return null;

        return (onMove, new ContentMove([], to, Landing, piece, part, root) { Carry = carry, At = _dropPoint }, own);
    }

    /// <summary>
    /// Where on the page the part a carry of a language's own would go into stands, let go at <paramref name="to"/>, as the language names
    /// it (<see cref="IOnMove.DropTarget"/>) — or null, where the carry is shown by what it would come to instead.
    /// </summary>
    private LayoutRect? Target(int to)
    {
        if (_carry is not { } carry || OwnMove(carry, to) is not var (onMove, move, _)) return null;

        ContentPart? target;
        try
        {
            target = onMove.DropTarget(move);
        }
        catch
        {
            return null;
        }

        if (target is null) return null;

        foreach (var (piece, where) in _laid.Root.Placed())
            if (ReferenceEquals(piece.Part, target)) return where;

        return null;
    }

    /// <summary>
    /// A move of characters and nothing else: every carried stretch emptied, and all of them written in at the drop.
    ///
    /// <para>
    /// The writes are offsets into the document as it stands, which the engine makes back to front, so nothing has to be
    /// shifted here. Where the drop is exactly at the start or the end of a carried stretch the characters go back where
    /// they came from, and the write that empties that stretch is the write that puts them back — two writes at one offset
    /// would turn on which of them the engine made first.
    /// </para>
    /// <para>
    /// <strong>What arrives from another language arrives as words.</strong> Characters carried within one language are
    /// already its own source and go in as they stand — dragging <c>\alpha</c> about inside a formula must not spell it
    /// again. Characters carried in from the prose around it are not its source and have never been put into its syntax,
    /// so they go in as words for its parser to spell (<see cref="ITranspile"/>), which is what stops a percent sign
    /// dragged into a formula commenting out the rest of it.
    /// </para>
    /// </summary>
    private static ContentChange? Carrying(ContentMove move)
    {
        // Characters let go inside themselves go nowhere. Only theirs to refuse: a language saying what a move means decides by
        // the piece it is let go on, and the nearest offset to a piece with no stops of its own can lie in what is carried.
        if (move.Carried.Any(range => move.To > range.Start && move.To < range.End)) return null;

        var carried = move.Text;
        var writes = new List<ContentWrite>(move.Carried.Count + 1);
        var into = move.Holds ? null : move.Part;
        var dropped = false;

        foreach (var range in move.Carried)
        {
            if (!dropped && (move.To == range.Start || move.To == range.End))
            {
                writes.Add(into is null
                    ? new ContentWrite(range.Start, range.Length, carried)
                    : ContentWrite.Words(into, range.Start, range.Length, carried));
                dropped = true;
                continue;
            }

            writes.Add(new ContentWrite(range.Start, range.Length, string.Empty));
        }

        if (!dropped)
            writes.Add(into is null
                ? new ContentWrite(move.To, 0, carried)
                : ContentWrite.Words(into, move.To, 0, carried));

        return new ContentChange(writes, Afterwards(writes, move.To) + carried.Length);
    }

    /// <summary>An offset in the source as it stands, read in the source a set of writes makes of it.</summary>
    private static int Afterwards(IEnumerable<ContentWrite> writes, int offset) =>
        offset + writes.Where(write => write.End <= offset).Sum(write => write.WrittenLength - write.Length);

    /// <summary>
    /// The stretch a change wrote, in the source it made: from the first write to the last of them.
    ///
    /// <para>
    /// One stretch rather than several, because what it is for is the accent the carried thing is drawn in while it is
    /// being carried — and a reader carrying three cells of a matrix is carrying one thing.
    /// </para>
    /// </summary>
    private static EditRange Wrote(ContentChange change)
    {
        var ordered = change.Writes.OrderBy(write => write.Start).ToList();
        var grown = 0;
        var from = -1;
        var to = 0;

        foreach (var write in ordered)
        {
            var at = write.Start + grown;

            if (from < 0) from = at;
            to = at + write.WrittenLength;
            grown += write.WrittenLength - write.Length;
        }

        return from < 0 ? default : new EditRange(from, Math.Max(0, to - from));
    }
}
